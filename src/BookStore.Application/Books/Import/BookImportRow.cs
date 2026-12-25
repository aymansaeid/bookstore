using BookStore.Domain.Books;

namespace BookStore.Application.Books.Import;

/// One spreadsheet row, already read into typed values. Null means the cell was
/// empty: for an existing book that keeps its current value.
public sealed record BookImportRow
{
    /// The spreadsheet's own row number, so messages can say "row 14".
    public int RowNumber { get; init; }

    public string? Isbn { get; init; }
    public string? Title { get; init; }
    public string? Subtitle { get; init; }
    public string? Author { get; init; }

    /// In the order they should be credited. Empty: keep the current ones.
    public IReadOnlyList<string> Muhaqqiqs { get; init; } = [];

    /// A category name, or "Parent › Child".
    public string? Category { get; init; }

    public decimal? Price { get; init; }
    public decimal? CompareAtPrice { get; init; }
    public int? Stock { get; init; }
    public BookFormat? Format { get; init; }
    public int? PageCount { get; init; }
    public int? Volumes { get; init; }
    public ReaderLevel? Level { get; init; }
    public string? Publisher { get; init; }
    public int? PublicationYear { get; init; }

    /// Two-letter code: ar, tr, en.
    public string? Language { get; init; }

    public string? Description { get; init; }
    public bool? InstallmentsAllowed { get; init; }
    public bool? Visible { get; init; }

    public int? WeightGrams { get; init; }
    public int? HeightMm { get; init; }
    public int? WidthMm { get; init; }
    public int? DepthMm { get; init; }
}

/// A row as read from the file, with what couldn't be read (text in a number
/// column, an unknown binding type...).
public sealed record ParsedBookRow(BookImportRow Row, IReadOnlyList<string> CellErrors);

public sealed record BookSheet(IReadOnlyList<ParsedBookRow> Rows, IReadOnlyList<string> Problems);

/// Reads the import file and writes the empty template. Lives in
/// Infrastructure: it depends on an Excel library.
public interface IBookSpreadsheet
{
    BookSheet Read(Stream xlsx);

    /// `categories`: every category as the template's dropdown shows it.
    byte[] CreateTemplate(IReadOnlyList<string> categories);
}
