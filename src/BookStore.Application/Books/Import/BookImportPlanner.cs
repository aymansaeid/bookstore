using System.Globalization;
using BookStore.Domain.Books;
using BookStore.Domain.Catalog;
using BookStore.Domain.Common;

namespace BookStore.Application.Books.Import;

public enum BookImportStatus
{
    New,
    Update,
    Unchanged,
    Error
}

public sealed record MuhaqqiqRef(int? Id, string Name);

/// What importing one row would do. The preview shows it; the import does it.
public sealed record BookImportPlan(
    BookImportStatus Status,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    IReadOnlyList<string> Changes,
    int? CategoryId,
    IReadOnlyList<MuhaqqiqRef>? Muhaqqiqs,
    bool DropOldCompareAtPrice);

/// Categories by the names the spreadsheet may use.
public sealed class CategoryIndex
{
    private readonly Dictionary<string, int?> _byKey = new(StringComparer.Ordinal);

    public IReadOnlyList<string> DisplayNames { get; }

    private CategoryIndex(IReadOnlyList<Category> categories)
    {
        var byId = categories.ToDictionary(c => c.Id);
        var names = new List<string>();

        foreach (var category in categories.OrderBy(c => c.ParentId is null ? c.DisplayOrder : byId.GetValueOrDefault(c.ParentId.Value)?.DisplayOrder ?? 0)
                     .ThenBy(c => c.ParentId is null ? 0 : 1).ThenBy(c => c.DisplayOrder))
        {
            var display = category.ParentId is { } parentId && byId.TryGetValue(parentId, out var parent)
                ? parent.Name + BookImportColumns.CategorySeparator + category.Name
                : category.Name;

            names.Add(display);
            _byKey[Key(display)] = category.Id;

            // The name alone works too, unless two categories share it.
            var nameKey = Key(category.Name);
            if (nameKey != Key(display))
                _byKey[nameKey] = _byKey.TryGetValue(nameKey, out var other) && other != category.Id ? null : category.Id;
        }

        DisplayNames = names;
    }

    public static CategoryIndex Build(IReadOnlyList<Category> categories) => new(categories);

    /// (id, null) when found; (null, message) otherwise.
    public (int? Id, string? Error) Resolve(string text)
    {
        var key = Key(text.Replace(">", BookImportColumns.CategorySeparator).Replace("/", BookImportColumns.CategorySeparator));

        if (!_byKey.TryGetValue(key, out var id))
            return (null, $"القسم «{text}» غير موجود. أضفه من صفحة الأقسام، أو اختر من قائمة القالب.");

        return id is null
            ? (null, $"هناك أكثر من قسم باسم «{text}». اكتبه مع القسم الأب، مثلاً: الحديث{BookImportColumns.CategorySeparator}{text}.")
            : (id, null);
    }

    private static string Key(string text) => string.Join('|',
        text.Split(BookImportColumns.CategorySeparator.Trim(), StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(SearchNormalizer.Normalize));
}

public sealed class MuhaqqiqIndex
{
    private readonly Dictionary<string, int> _byName = new(StringComparer.Ordinal);

    private MuhaqqiqIndex(IEnumerable<Muhaqqiq> muhaqqiqs)
    {
        foreach (var m in muhaqqiqs)
            _byName.TryAdd(SearchNormalizer.Normalize(m.Name), m.Id);
    }

    public static MuhaqqiqIndex Build(IEnumerable<Muhaqqiq> muhaqqiqs) => new(muhaqqiqs);

    public int? Find(string name) => _byName.TryGetValue(SearchNormalizer.Normalize(name), out var id) ? id : null;
}

/// The rules for one row, shared by the preview and the import, so the preview
/// never promises something the import then refuses.
public static class BookImportPlanner
{
    public const int DefaultWeightGrams = 800;
    public const int DefaultHeightMm = 240;
    public const int DefaultWidthMm = 170;
    public const int DefaultDepthMm = 40;
    public const BookFormat DefaultFormat = BookFormat.Hardcover;
    public const string DefaultLanguage = "ar";
    public const int MaxMuhaqqiqNameLength = 200;
    public const decimal MaxPrice = 10_000_000m;
    public const int MaxStock = 1_000_000;

    /// The identity of a row in the file: its ISBN, or its title and author.
    public static string MatchKey(BookImportRow row) =>
        BookImportColumns.NormalizeIsbn(row.Isbn) is { Length: > 0 } isbn
            ? "isbn:" + isbn
            : "title:" + SearchNormalizer.Normalize(row.Title) + "|" + SearchNormalizer.Normalize(row.Author);

    /// A book without an ISBN is the same book when title and author match.
    public static bool SameTitleAndAuthor(Book book, BookImportRow row) =>
        string.IsNullOrEmpty(book.Isbn)
        && SearchNormalizer.Normalize(book.Title) == SearchNormalizer.Normalize(row.Title)
        && SearchNormalizer.Normalize(book.Author) == SearchNormalizer.Normalize(row.Author);

    public static BookImportPlan Plan(
        BookImportRow row, IReadOnlyList<string> cellErrors, Book? existing, CategoryIndex categories, MuhaqqiqIndex muhaqqiqs,
        TimeProvider? timeProvider = null)
    {
        var errors = new List<string>(cellErrors);
        var warnings = new List<string>();
        var isNew = existing is null;

        Required(isNew, row.Title, "العنوان", errors);
        Required(isNew, row.Author, "المؤلف", errors);
        Required(isNew, row.Price, "السعر", errors);
        Required(isNew, row.Stock, "الكمية", errors);
        Required(isNew, row.PageCount, "عدد الصفحات", errors);

        MaxLength(row.Title, 500, "العنوان", errors);
        MaxLength(row.Subtitle, 500, "العنوان الفرعي", errors);
        MaxLength(row.Author, 300, "المؤلف", errors);
        MaxLength(row.Publisher, 300, "الناشر", errors);
        MaxLength(row.Description, 4000, "الوصف", errors);

        if (row.Isbn is { Length: > 0 } rawIsbn)
        {
            var isbn = BookImportColumns.NormalizeIsbn(rawIsbn);
            if (isbn.Length == 0)
                errors.Add($"الـ ISBN «{rawIsbn}» لا يحتوي أرقاماً.");
            else if (isbn.Length > 20)
                errors.Add("الـ ISBN أطول من 20 رقماً.");
            else if (isbn.Length is not (10 or 13))
                warnings.Add($"الـ ISBN «{isbn}» يكون عادةً 10 أو 13 رقماً. تأكّد منه.");
        }

        var price = row.Price ?? existing?.Price.Amount;
        if (row.Price is { } p && (p <= 0 || p > MaxPrice || decimal.Round(p, 2) != p))
            errors.Add("يجب أن يكون السعر رقماً أكبر من صفر، بخانتين عشريتين على الأكثر.");

        var dropOldCompareAt = false;
        if (row.CompareAtPrice is { } was)
        {
            if (was <= 0 || was > MaxPrice || decimal.Round(was, 2) != was)
                errors.Add("يجب أن يكون السعر قبل الخصم رقماً أكبر من صفر.");
            else if (price is { } current && was <= current)
                errors.Add("يجب أن يكون السعر قبل الخصم أعلى من السعر.");
        }
        else if (existing?.CompareAtPrice is { } oldWas && price is { } newPrice && oldWas <= newPrice)
        {
            dropOldCompareAt = true;
            warnings.Add("السعر الجديد أعلى من «السعر قبل الخصم» القديم، فسيُلغى الخصم.");
        }

        if (row.Stock is { } stock)
        {
            if (stock is < 0 or > MaxStock)
                errors.Add("يجب أن تكون الكمية عدداً صحيحاً، صفراً أو أكثر.");
            else if (existing is not null && stock < existing.ReservedQuantity)
                errors.Add($"هناك {existing.ReservedQuantity} نسخ محجوزة في طلبات لم تُدفع بعد، فلا يمكن أن تقل الكمية عن هذا الرقم.");
        }

        Range(row.PageCount, 1, 50_000, "عدد الصفحات", errors);
        Range(row.Volumes, 1, Book.MaxVolumes, "عدد المجلدات", errors);
        Range(row.WeightGrams, 1, 50_000, "الوزن", errors);
        Range(row.HeightMm, 1, 2_000, "الطول", errors);
        Range(row.WidthMm, 1, 2_000, "العرض", errors);
        Range(row.DepthMm, 1, 1_000, "السماكة", errors);

        var thisYear = (timeProvider ?? TimeProvider.System).GetUtcNow().Year;
        Range(row.PublicationYear, 1000, thisYear + 1, "سنة النشر", errors);

        int? categoryId = existing?.CategoryId;
        if (row.Category is { Length: > 0 } categoryText)
        {
            var (id, error) = categories.Resolve(categoryText);
            if (error is not null)
                errors.Add(error);
            categoryId = id;
        }
        else if (isNew)
        {
            warnings.Add("بلا قسم: لن يظهر الكتاب عند تصفّح الأقسام.");
        }

        List<MuhaqqiqRef>? muhaqqiqRefs = null;
        if (row.Muhaqqiqs.Count > 0)
        {
            var names = row.Muhaqqiqs.Select(n => n.Trim()).Where(n => n.Length > 0)
                .DistinctBy(SearchNormalizer.Normalize).ToList();

            if (names.Count > Book.MaxMuhaqqiqs)
                errors.Add($"يقبل الكتاب {Book.MaxMuhaqqiqs} محققين على الأكثر.");
            if (names.Any(n => n.Length > MaxMuhaqqiqNameLength))
                errors.Add($"اسم المحقق أطول من {MaxMuhaqqiqNameLength} حرفاً. تأكّد من الفصل بين الأسماء بـ «،».");

            // New names are listed once for the whole file (the preview's
            // NewMuhaqqiqs), not on every row that mentions them.
            muhaqqiqRefs = names.Select(n => new MuhaqqiqRef(muhaqqiqs.Find(n), n)).ToList();
        }

        if (errors.Count > 0)
            return new BookImportPlan(BookImportStatus.Error, errors, warnings, [], categoryId, muhaqqiqRefs, false);

        if (existing is null)
            return new BookImportPlan(BookImportStatus.New, errors, warnings, [], categoryId, muhaqqiqRefs, false);

        var changes = Changes(row, existing, categoryId, muhaqqiqRefs, dropOldCompareAt);
        return new BookImportPlan(
            changes.Count == 0 ? BookImportStatus.Unchanged : BookImportStatus.Update,
            errors, warnings, changes, categoryId, muhaqqiqRefs, dropOldCompareAt);
    }

    private static List<string> Changes(
        BookImportRow row, Book book, int? categoryId, IReadOnlyList<MuhaqqiqRef>? muhaqqiqs, bool dropOldCompareAt)
    {
        var changes = new List<string>();
        void Text(string? value, string? current, string label)
        {
            if (value is not null && value.Trim() != (current ?? string.Empty))
                changes.Add(label);
        }
        void Value<T>(T? value, T current, string label) where T : struct
        {
            if (value is { } v && !EqualityComparer<T>.Default.Equals(v, current))
                changes.Add(label);
        }

        Text(row.Title, book.Title, "العنوان");
        Text(row.Subtitle, book.Subtitle, "العنوان الفرعي");
        Text(row.Author, book.Author, "المؤلف");
        Text(row.Publisher, book.Publisher, "الناشر");
        Text(row.Description, book.Description, "الوصف");
        Text(row.Language, book.Language, "اللغة");
        Value(row.Price, book.Price.Amount, "السعر");
        Value(row.Stock, book.StockQuantity, "الكمية");
        Value(row.Format, book.Format, "التجليد");
        Value(row.PageCount, book.PageCount, "عدد الصفحات");
        Value(row.InstallmentsAllowed, book.InstallmentsAllowed, "التقسيط");
        Value(row.Visible, book.IsActive, "الظهور بالموقع");

        if (row.CompareAtPrice is { } was && was != book.CompareAtPrice || dropOldCompareAt)
            changes.Add("السعر قبل الخصم");
        if (row.Volumes is { } volumes && volumes != book.Volumes)
            changes.Add("عدد المجلدات");
        if (row.Level is { } level && level != book.Level)
            changes.Add("المستوى");
        if (row.PublicationYear is { } year && year != book.PublicationDate?.Year)
            changes.Add("سنة النشر");
        if (row.WeightGrams is { } w && w != book.Dimensions.WeightGrams
            || row.HeightMm is { } h && h != book.Dimensions.HeightMm
            || row.WidthMm is { } wd && wd != book.Dimensions.WidthMm
            || row.DepthMm is { } d && d != book.Dimensions.DepthMm)
            changes.Add("المقاس والوزن");
        if (categoryId != book.CategoryId)
            changes.Add("القسم");
        if (muhaqqiqs is not null
            && (muhaqqiqs.Any(m => m.Id is null) || !muhaqqiqs.Select(m => m.Id!.Value).SequenceEqual(book.OrderedMuhaqqiqIds)))
            changes.Add("المحققون");

        return changes;
    }

    private static void Required<T>(bool isNew, T? value, string label, List<string> errors)
    {
        // A cell that couldn't be read is already reported; "empty" would repeat it.
        var unreadable = errors.Any(e => e.StartsWith($"«{label}»", StringComparison.Ordinal));
        if (isNew && !unreadable && (value is null || value is string { Length: 0 }))
            errors.Add($"«{label}» فارغ، وهو مطلوب للكتاب الجديد.");
    }

    private static void MaxLength(string? value, int max, string label, List<string> errors)
    {
        if (value is { } v && v.Length > max)
            errors.Add($"«{label}» أطول من {max.ToString(CultureInfo.InvariantCulture)} حرفاً.");
    }

    private static void Range(int? value, int min, int max, string label, List<string> errors)
    {
        if (value is { } v && (v < min || v > max))
            errors.Add($"«{label}» يجب أن يكون بين {min.ToString(CultureInfo.InvariantCulture)} و{max.ToString(CultureInfo.InvariantCulture)}.");
    }
}
