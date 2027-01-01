using System.Globalization;
using BookStore.Domain.Books;

namespace BookStore.Application.Books.Import;

public enum BookImportColumn
{
    Isbn, Title, Subtitle, Author, Muhaqqiqs, Category, Price, CompareAtPrice, Stock, Format, PageCount,
    Volumes, Level, Publisher, PublicationYear, Language, Description, InstallmentsAllowed, Visible,
    WeightGrams, HeightMm, WidthMm, DepthMm
}

public sealed record BookImportColumnInfo(BookImportColumn Column, string Header, bool RequiredForNew, string Hint, int Width);

/// The template's columns and the words accepted in them. The reader finds
/// columns by header, so their order in the file doesn't matter.
public static class BookImportColumns
{
    public static readonly IReadOnlyList<BookImportColumnInfo> All =
    [
        new(BookImportColumn.Isbn, "ISBN", false,
            "أرقام فقط بلا مسافات. به يُعرف الكتاب: إذا رفعت الملف مرة أخرى بالـ ISBN نفسه يُحدَّث الكتاب ولا يُضاف مرتين.", 18),
        new(BookImportColumn.Title, "العنوان", true, "اسم الكتاب كما يظهر بالموقع.", 36),
        new(BookImportColumn.Subtitle, "العنوان الفرعي", false, "", 24),
        new(BookImportColumn.Author, "المؤلف", true, "", 24),
        new(BookImportColumn.Muhaqqiqs, "المحققون", false,
            "إذا كانوا أكثر من واحد فافصل بينهم بـ «،». الاسم الجديد يُضاف إلى قائمة المحققين تلقائياً.", 28),
        new(BookImportColumn.Category, "القسم", false, "اختر من القائمة. تُضاف الأقسام من لوحة الإدارة أولاً.", 26),
        new(BookImportColumn.Price, "السعر", true, "بالدولار الأمريكي ($). يظهر للزبون بالليرة حسب سعر الصرف تلقائياً.", 11),
        new(BookImportColumn.CompareAtPrice, "السعر قبل الخصم", false, "بالدولار. فقط إذا كان هناك خصم، ويجب أن يكون أعلى من السعر.", 14),
        new(BookImportColumn.Stock, "الكمية", true, "عدد النسخ الموجودة لديكم الآن.", 10),
        new(BookImportColumn.Format, "التجليد", false, "اختر من القائمة. الافتراضي: مجلد.", 16),
        new(BookImportColumn.PageCount, "عدد الصفحات", true, "مجموع صفحات كل المجلدات.", 12),
        new(BookImportColumn.Volumes, "عدد المجلدات", false, "", 12),
        new(BookImportColumn.Level, "المستوى", false, "", 12),
        new(BookImportColumn.Publisher, "الناشر", false, "", 22),
        new(BookImportColumn.PublicationYear, "سنة النشر", false, "السنة الميلادية، مثلاً 2019.", 10),
        new(BookImportColumn.Language, "لغة الكتاب", false, "الافتراضي: العربية.", 12),
        new(BookImportColumn.Description, "الوصف", false, "نبذة عن الكتاب والتحقيق، حتى 4000 حرف.", 50),
        new(BookImportColumn.InstallmentsAllowed, "التقسيط", false, "نعم أو لا. الافتراضي: لا.", 9),
        new(BookImportColumn.Visible, "يظهر بالموقع", false, "نعم أو لا. الافتراضي: نعم.", 11),
        new(BookImportColumn.WeightGrams, "الوزن (غرام)", false, "اختياري، ولا يظهر للزبون.", 11),
        new(BookImportColumn.HeightMm, "الطول (مم)", false, "اختياري.", 10),
        new(BookImportColumn.WidthMm, "العرض (مم)", false, "اختياري.", 10),
        new(BookImportColumn.DepthMm, "السماكة (مم)", false, "اختياري.", 10)
    ];

    public static readonly IReadOnlyList<(BookFormat Value, string Label)> Formats =
    [
        (BookFormat.Hardcover, "مجلد"),
        (BookFormat.Paperback, "غلاف عادي"),
        (BookFormat.BoxSet, "مجموعة بعلبة")
    ];

    public static readonly IReadOnlyList<(ReaderLevel Value, string Label)> Levels =
    [
        (ReaderLevel.Beginner, "مبتدئ"),
        (ReaderLevel.Intermediate, "متوسط"),
        (ReaderLevel.Specialist, "متخصص")
    ];

    public static readonly IReadOnlyList<(string Code, string Label)> Languages =
    [
        ("ar", "العربية"),
        ("tr", "التركية"),
        ("en", "الإنجليزية")
    ];

    public const string Yes = "نعم";
    public const string No = "لا";

    /// "Parent › Child", or the name alone for a top-level category.
    public const string CategorySeparator = " › ";

    /// Muhaqqiqs: Arabic or Latin comma, or a new line.
    public static readonly char[] ListSeparators = ['،', ',', '\n', ';', '؛'];

    public static BookImportColumn? FindByHeader(string header)
    {
        var clean = CleanHeader(header);
        return All.FirstOrDefault(c => CleanHeader(c.Header) == clean)?.Column;
    }

    public static BookFormat? ParseFormat(string text) => Match(text, Formats, extra: new()
    {
        ["hardcover"] = BookFormat.Hardcover, ["مجلدة"] = BookFormat.Hardcover, ["كرتونيه"] = BookFormat.Hardcover,
        ["paperback"] = BookFormat.Paperback, ["عادي"] = BookFormat.Paperback, ["ورقي"] = BookFormat.Paperback,
        ["boxset"] = BookFormat.BoxSet, ["علبه"] = BookFormat.BoxSet, ["مجموعه"] = BookFormat.BoxSet
    });

    public static ReaderLevel? ParseLevel(string text) => Match(text, Levels, extra: new()
    {
        ["beginner"] = ReaderLevel.Beginner, ["intermediate"] = ReaderLevel.Intermediate,
        ["specialist"] = ReaderLevel.Specialist, ["مختص"] = ReaderLevel.Specialist
    });

    public static string? ParseLanguage(string text)
    {
        var key = Key(text);
        foreach (var (code, label) in Languages)
            if (key == code || key == Key(label) || key == Key(label.Replace("ال", "")))
                return code;

        return key switch
        {
            "arabic" or "عربي" or "arapca" => "ar",
            "turkish" or "تركي" or "turkce" => "tr",
            "english" or "انجليزي" or "ingilizce" => "en",
            _ => null
        };
    }

    public static bool? ParseYesNo(string text) => Key(text) switch
    {
        "نعم" or "اي" or "ايه" or "yes" or "y" or "evet" or "true" or "1" or "✓" or "✔" => true,
        "لا" or "no" or "n" or "hayir" or "false" or "0" or "✗" or "✘" => false,
        _ => null
    };

    /// Prices are kept in dollars: a price cell written in lira ("540 TL",
    /// "₺540") is refused rather than stored as $540.
    public static bool MentionsLira(string text) =>
        text.Contains('₺') || text.Contains("TL", StringComparison.OrdinalIgnoreCase)
        || text.Contains("TRY", StringComparison.OrdinalIgnoreCase) || text.Contains("ليرة");

    /// Arabic-Indic digits to 0-9, and "1.250,50" or "1,250.50" to a number.
    public static decimal? ParseNumber(string text)
    {
        var s = ToAsciiDigits(text).Replace("₺", "").Replace("TL", "", StringComparison.OrdinalIgnoreCase)
            .Replace("TRY", "", StringComparison.OrdinalIgnoreCase)
            .Replace("$", "").Replace("USD", "", StringComparison.OrdinalIgnoreCase)
            .Replace(" ", "").Replace("\u00A0", "")
            .Replace('٫', '.').Replace('٬', ',');
        if (s.Length == 0)
            return null;

        var lastDot = s.LastIndexOf('.');
        var lastComma = s.LastIndexOf(',');

        if (lastDot >= 0 && lastComma >= 0)
            s = lastComma > lastDot ? s.Replace(".", "").Replace(',', '.') : s.Replace(",", "");
        else if (lastComma >= 0)
            // "1250,5" is a decimal; "1,250" (three digits after) is thousands.
            s = s.Length - lastComma - 1 == 3 && s.Count(c => c == ',') >= 1 && !s.Contains('.')
                ? s.Replace(",", "")
                : s.Replace(',', '.');

        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var value) ? value : null;
    }

    public static string ToAsciiDigits(string text)
    {
        var chars = text.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= '٠' and <= '٩')
                chars[i] = (char)('0' + (chars[i] - '٠'));
            else if (chars[i] is >= '۰' and <= '۹')
                chars[i] = (char)('0' + (chars[i] - '۰'));
        }
        return new string(chars);
    }

    /// Digits and a final X only: "978-9953-52-084-8" and "9789953520848" are the same book.
    public static string NormalizeIsbn(string? isbn) =>
        new(ToAsciiDigits(isbn ?? string.Empty).ToUpperInvariant().Where(c => char.IsAsciiDigit(c) || c == 'X').ToArray());

    public static string FormatLabel(BookFormat format) => Formats.First(f => f.Value == format).Label;
    public static string LevelLabel(ReaderLevel level) => Levels.First(l => l.Value == level).Label;

    private static T? Match<T>(string text, IReadOnlyList<(T Value, string Label)> options, Dictionary<string, T> extra)
        where T : struct
    {
        var key = Key(text);
        foreach (var (value, label) in options)
            if (key == Key(label))
                return value;

        return extra.TryGetValue(key, out var found) ? found : null;
    }

    private static string Key(string text) => Domain.Common.SearchNormalizer.Normalize(text).Replace(" ", "");

    private static string CleanHeader(string header)
    {
        // "السعر *" and "السعر (₺)" both mean the price column.
        var cut = header.IndexOfAny(['*', '(']);
        return Key(cut >= 0 ? header[..cut] : header);
    }
}
