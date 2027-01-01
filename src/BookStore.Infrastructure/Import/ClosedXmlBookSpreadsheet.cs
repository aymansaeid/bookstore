using System.Globalization;
using BookStore.Application.Books.Import;
using ClosedXML.Excel;

namespace BookStore.Infrastructure.Import;

public sealed class ClosedXmlBookSpreadsheet : IBookSpreadsheet
{
    public const int MaxRows = 5_000;

    private const string BooksSheet = "الكتب";
    private const string ListsSheet = "القوائم";
    private const string HelpSheet = "التعليمات";

    private static readonly XLColor HeaderFill = XLColor.FromHtml("#1C1917");
    private static readonly XLColor RequiredFill = XLColor.FromHtml("#B91C1C");
    private static readonly XLColor HintFill = XLColor.FromHtml("#F5F0E8");

    public BookSheet Read(Stream xlsx)
    {
        XLWorkbook workbook;
        try
        {
            workbook = new XLWorkbook(xlsx);
        }
        catch (Exception)
        {
            return new BookSheet([], ["الملف ليس ملف Excel سليماً. افتحه في Excel واحفظه من جديد بصيغة ‎.xlsx."]);
        }

        using (workbook)
        {
            var sheet = workbook.Worksheets.FirstOrDefault(w => w.Name == BooksSheet) ?? workbook.Worksheets.First();

            // The header is the first row with at least two known column names
            // (a title line above it is fine).
            IXLRow? headerRow = null;
            var columns = new Dictionary<BookImportColumn, int>();
            foreach (var row in sheet.RowsUsed().Take(10))
            {
                var found = new Dictionary<BookImportColumn, int>();
                foreach (var cell in row.CellsUsed())
                    if (BookImportColumns.FindByHeader(cell.GetString()) is { } column)
                        found.TryAdd(column, cell.Address.ColumnNumber);

                if (found.Count >= 2)
                {
                    headerRow = row;
                    columns = found;
                    break;
                }
            }

            if (headerRow is null)
                return new BookSheet([], ["لم نجد سطر العناوين (العنوان، المؤلف، السعر…). استخدم القالب من صفحة الاستيراد."]);

            var problems = new List<string>();
            foreach (var required in BookImportColumns.All.Where(c => c.RequiredForNew && !columns.ContainsKey(c.Column)))
                problems.Add($"عمود «{required.Header}» غير موجود في الملف.");
            if (!columns.ContainsKey(BookImportColumn.Isbn))
                problems.Add("لا يوجد عمود ISBN، فسيُعرف كل كتاب بعنوانه ومؤلفه فقط.");

            var rows = new List<ParsedBookRow>();
            var lastRow = sheet.LastRowUsed()?.RowNumber() ?? 0;

            for (var number = headerRow.RowNumber() + 1; number <= lastRow; number++)
            {
                var row = sheet.Row(number);
                if (columns.Values.All(c => row.Cell(c).IsEmpty() || row.Cell(c).GetString().Trim().Length == 0))
                    continue;

                if (rows.Count == MaxRows)
                {
                    problems.Add($"في الملف أكثر من {MaxRows} كتاب. قسّمه إلى ملفات أصغر.");
                    break;
                }

                rows.Add(ReadRow(row, number, columns));
            }

            if (rows.Count == 0)
                problems.Add("لا يوجد أي كتاب تحت سطر العناوين.");

            return new BookSheet(rows, problems);
        }
    }

    private static ParsedBookRow ReadRow(IXLRow row, int number, Dictionary<BookImportColumn, int> columns)
    {
        var errors = new List<string>();
        var cells = new CellReader(row, columns, errors);

        var result = new BookImportRow
        {
            RowNumber = number,
            Isbn = cells.Isbn(),
            Title = cells.Text(BookImportColumn.Title),
            Subtitle = cells.Text(BookImportColumn.Subtitle),
            Author = cells.Text(BookImportColumn.Author),
            Muhaqqiqs = cells.Text(BookImportColumn.Muhaqqiqs) is { } names
                ? names.Split(BookImportColumns.ListSeparators, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                : [],
            Category = cells.Text(BookImportColumn.Category),
            Price = cells.Decimal(BookImportColumn.Price, "السعر"),
            CompareAtPrice = cells.Decimal(BookImportColumn.CompareAtPrice, "السعر قبل الخصم"),
            Stock = cells.Integer(BookImportColumn.Stock, "الكمية"),
            Format = cells.Choice(BookImportColumn.Format, "التجليد", BookImportColumns.ParseFormat,
                string.Join("، ", BookImportColumns.Formats.Select(f => f.Label))),
            PageCount = cells.Integer(BookImportColumn.PageCount, "عدد الصفحات"),
            Volumes = cells.Integer(BookImportColumn.Volumes, "عدد المجلدات"),
            Level = cells.Choice(BookImportColumn.Level, "المستوى", BookImportColumns.ParseLevel,
                string.Join("، ", BookImportColumns.Levels.Select(l => l.Label))),
            Publisher = cells.Text(BookImportColumn.Publisher),
            PublicationYear = cells.Year(),
            Language = cells.Choice(BookImportColumn.Language, "لغة الكتاب", BookImportColumns.ParseLanguage,
                string.Join("، ", BookImportColumns.Languages.Select(l => l.Label))),
            Description = cells.Text(BookImportColumn.Description),
            InstallmentsAllowed = cells.Choice(BookImportColumn.InstallmentsAllowed, "التقسيط", BookImportColumns.ParseYesNo, "نعم، لا"),
            Visible = cells.Choice(BookImportColumn.Visible, "يظهر بالموقع", BookImportColumns.ParseYesNo, "نعم، لا"),
            WeightGrams = cells.Integer(BookImportColumn.WeightGrams, "الوزن"),
            HeightMm = cells.Integer(BookImportColumn.HeightMm, "الطول"),
            WidthMm = cells.Integer(BookImportColumn.WidthMm, "العرض"),
            DepthMm = cells.Integer(BookImportColumn.DepthMm, "السماكة")
        };

        return new ParsedBookRow(result, errors);
    }

    /// Reads typed values out of one row, collecting what couldn't be read.
    private sealed class CellReader(IXLRow row, Dictionary<BookImportColumn, int> columns, List<string> errors)
    {
        private IXLCell? Cell(BookImportColumn column) =>
            columns.TryGetValue(column, out var number) && !row.Cell(number).IsEmpty() ? row.Cell(number) : null;

        public string? Text(BookImportColumn column)
        {
            var text = Cell(column)?.GetFormattedString().Trim();
            return string.IsNullOrEmpty(text) ? null : text;
        }

        /// Excel turns long numbers into 9.78995E+12: read the number itself.
        public string? Isbn()
        {
            var cell = Cell(BookImportColumn.Isbn);
            if (cell is null)
                return null;

            if (cell.DataType == XLDataType.Number)
                return decimal.Truncate((decimal)cell.GetDouble()).ToString(CultureInfo.InvariantCulture);

            var text = cell.GetString().Trim();
            return text.Length == 0 ? null : text;
        }

        public decimal? Decimal(BookImportColumn column, string label)
        {
            var cell = Cell(column);
            if (cell is null)
                return null;

            if (cell.DataType == XLDataType.Number)
                return decimal.Round((decimal)cell.GetDouble(), 4);

            var text = cell.GetString().Trim();
            if (text.Length == 0)
                return null;

            if (column is BookImportColumn.Price or BookImportColumn.CompareAtPrice && BookImportColumns.MentionsLira(text))
            {
                errors.Add($"«{label}»: «{text}» بالليرة. الأسعار تُكتب بالدولار.");
                return null;
            }

            if (BookImportColumns.ParseNumber(text) is { } value)
                return value;

            errors.Add($"«{label}»: «{text}» ليس رقماً.");
            return null;
        }

        public int? Integer(BookImportColumn column, string label)
        {
            if (Decimal(column, label) is not { } value)
                return null;

            if (value == decimal.Truncate(value) && value is >= int.MinValue and <= int.MaxValue)
                return (int)value;

            errors.Add($"«{label}» يجب أن يكون عدداً صحيحاً بلا كسور.");
            return null;
        }

        public int? Year()
        {
            var cell = Cell(BookImportColumn.PublicationYear);
            if (cell is null)
                return null;

            // A date typed into the year column: keep its year.
            if (cell.DataType == XLDataType.DateTime)
                return cell.GetDateTime().Year;

            return Integer(BookImportColumn.PublicationYear, "سنة النشر");
        }

        public T? Choice<T>(BookImportColumn column, string label, Func<string, T?> parse, string allowed) where T : struct
        {
            if (Text(column) is not { } text)
                return null;

            if (parse(text) is { } value)
                return value;

            errors.Add($"«{label}»: «{text}» ليس من الخيارات ({allowed}).");
            return null;
        }

        public string? Choice(BookImportColumn column, string label, Func<string, string?> parse, string allowed)
        {
            if (Text(column) is not { } text)
                return null;

            if (parse(text) is { } value)
                return value;

            errors.Add($"«{label}»: «{text}» ليس من الخيارات ({allowed}).");
            return null;
        }
    }

    public byte[] CreateTemplate(IReadOnlyList<string> categories)
    {
        using var workbook = new XLWorkbook { RightToLeft = true };

        var books = workbook.Worksheets.Add(BooksSheet);
        var lists = workbook.Worksheets.Add(ListsSheet);
        var help = workbook.Worksheets.Add(HelpSheet);
        books.RightToLeft = lists.RightToLeft = help.RightToLeft = true;

        // Dropdown sources live on a hidden sheet: a list typed into the rule
        // itself is limited to 255 characters, too short for the categories.
        var choiceLists = new Dictionary<BookImportColumn, IReadOnlyList<string>>
        {
            [BookImportColumn.Category] = categories,
            [BookImportColumn.Format] = BookImportColumns.Formats.Select(f => f.Label).ToList(),
            [BookImportColumn.Level] = BookImportColumns.Levels.Select(l => l.Label).ToList(),
            [BookImportColumn.Language] = BookImportColumns.Languages.Select(l => l.Label).ToList(),
            [BookImportColumn.InstallmentsAllowed] = [BookImportColumns.Yes, BookImportColumns.No],
            [BookImportColumn.Visible] = [BookImportColumns.Yes, BookImportColumns.No]
        };

        var listColumn = 1;
        var ranges = new Dictionary<BookImportColumn, string>();
        foreach (var (column, values) in choiceLists)
        {
            if (values.Count == 0)
                continue;

            for (var i = 0; i < values.Count; i++)
                lists.Cell(i + 1, listColumn).SetValue(values[i]);

            var letter = XLHelper.GetColumnLetterFromNumber(listColumn);
            ranges[column] = $"'{ListsSheet}'!${letter}$1:${letter}${values.Count}";
            listColumn++;
        }
        lists.Visibility = XLWorksheetVisibility.Hidden;

        const int lastDataRow = MaxRows + 1;
        for (var i = 0; i < BookImportColumns.All.Count; i++)
        {
            var info = BookImportColumns.All[i];
            var number = i + 1;
            var header = books.Cell(1, number);

            header.SetValue(info.RequiredForNew ? info.Header + " *" : info.Header);
            header.Style.Font.Bold = true;
            header.Style.Font.FontColor = XLColor.White;
            header.Style.Fill.BackgroundColor = info.RequiredForNew ? RequiredFill : HeaderFill;
            header.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            header.Style.Alignment.WrapText = true;
            if (info.Hint.Length > 0)
                header.CreateComment().AddText(info.Hint);

            books.Column(number).Width = info.Width;
            var data = books.Range(2, number, lastDataRow, number);

            switch (info.Column)
            {
                // Text, or Excel turns 9789953520848 into 9.78995E+12.
                case BookImportColumn.Isbn:
                    data.Style.NumberFormat.Format = "@";
                    break;
                case BookImportColumn.Price or BookImportColumn.CompareAtPrice:
                    data.Style.NumberFormat.Format = "#,##0.00";
                    data.CreateDataValidation().Decimal.GreaterThan(0);
                    break;
                case BookImportColumn.Stock:
                    data.CreateDataValidation().WholeNumber.EqualOrGreaterThan(0);
                    break;
                case BookImportColumn.PageCount or BookImportColumn.Volumes or BookImportColumn.WeightGrams
                    or BookImportColumn.HeightMm or BookImportColumn.WidthMm or BookImportColumn.DepthMm:
                    data.CreateDataValidation().WholeNumber.GreaterThan(0);
                    break;
                case BookImportColumn.Description:
                    data.Style.Alignment.WrapText = true;
                    break;
            }

            if (ranges.TryGetValue(info.Column, out var source))
            {
                var validation = data.CreateDataValidation();
                validation.List(source, true);
                validation.ErrorTitle = info.Header;
                validation.ErrorMessage = "اختر من القائمة.";
            }
        }

        books.Row(1).Height = 34;
        books.SheetView.FreezeRows(1);
        books.SheetView.FreezeColumns(2);

        WriteHelp(help, categories.Count);
        books.SetTabActive();
        books.Select();

        using var output = new MemoryStream();
        workbook.SaveAs(output);
        return output.ToArray();
    }

    private static void WriteHelp(IXLWorksheet help, int categoryCount)
    {
        string[] lines =
        [
            "طريقة تعبئة الملف",
            "",
            "١. كل كتاب في سطر، في ورقة «الكتب». الأعمدة الحمراء مطلوبة لكل كتاب جديد.",
            "٢. الـ ISBN هوية الكتاب. إذا رفعت الملف مرة أخرى، تُحدَّث الكتب الموجودة بالـ ISBN نفسه ولا تُضاف مرتين.",
            "٣. الكتاب الذي لا ISBN له يُعرف بعنوانه ومؤلفه معاً.",
            "٤. عند تحديث كتاب موجود تبقى الخانة الفارغة على قيمتها الحالية، فيمكنك رفع ملف فيه الـ ISBN والسعر والكمية فقط.",
            "٥. المحققون: إذا كانوا أكثر من واحد فافصل بينهم بـ «،». الاسم الجديد يُضاف إلى قائمة المحققين تلقائياً.",
            categoryCount > 0
                ? "٦. القسم: اختر من القائمة. لقسم جديد أضفه من لوحة الإدارة ثم نزّل القالب من جديد."
                : "٦. لا توجد أقسام بعد. أضفها من لوحة الإدارة أولاً، ثم نزّل القالب من جديد لتظهر في القائمة.",
            "٧. السعر بالدولار الأمريكي ($)، ويظهر للزبون بالليرة حسب سعر الصرف. «السعر قبل الخصم» فقط إذا كان هناك خصم، ويجب أن يكون أعلى من السعر.",
            "٨. الوزن والمقاسات اختيارية ولا تظهر للزبون.",
            "",
            "قبل الحفظ يعرض الموقع معاينة: ما سيُضاف، وما سيُحدَّث، وأين الأخطاء مع رقم السطر.",
            "",
            "الصور: صوّر كل غلاف وسمِّ الصورة برقم ISBN الكتاب (مثلاً 9789953520848.jpg)،",
            "وارفع الصور كلها دفعة واحدة من صفحة الاستيراد. للصورة الثانية للكتاب نفسه: 9789953520848-2.jpg"
        ];

        for (var i = 0; i < lines.Length; i++)
            help.Cell(i + 1, 1).SetValue(lines[i]);

        help.Cell(1, 1).Style.Font.Bold = true;
        help.Cell(1, 1).Style.Font.FontSize = 14;
        help.Column(1).Width = 110;
        help.Range(1, 1, lines.Length, 1).Style.Fill.BackgroundColor = HintFill;
    }
}
