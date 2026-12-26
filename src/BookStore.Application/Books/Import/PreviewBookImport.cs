using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Common;
using BookStore.Domain.Books;

namespace BookStore.Application.Books.Import;

public sealed record BookImportPreviewRowDto(
    int RowNumber,
    BookImportStatus Status,
    int? BookId,
    string Title,
    IReadOnlyList<string> Changes,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings,
    BookImportRow Row);

public sealed record BookImportPreviewDto(
    int Total,
    int New,
    int Update,
    int Unchanged,
    int Errors,
    IReadOnlyList<string> FileProblems,
    IReadOnlyList<string> NewMuhaqqiqs,
    IReadOnlyList<BookImportPreviewRowDto> Rows);

/// What importing the file would do, row by row. Changes nothing.
public sealed record PreviewBookImportQuery(BookSheet Sheet) : IQuery<BookImportPreviewDto>;

public sealed class PreviewBookImportQueryHandler(
    IBookRepository bookRepository,
    ICategoryRepository categoryRepository,
    IMuhaqqiqRepository muhaqqiqRepository,
    TimeProvider timeProvider)
    : IQueryHandler<PreviewBookImportQuery, BookImportPreviewDto>
{
    public async Task<Result<BookImportPreviewDto>> Handle(PreviewBookImportQuery query, CancellationToken ct)
    {
        var books = await bookRepository.ListAsync(includeInactive: true, ct);
        var categories = CategoryIndex.Build(await categoryRepository.ListAsync(includeInactive: true, ct));
        var muhaqqiqs = MuhaqqiqIndex.Build(await muhaqqiqRepository.ListAsync(includeInactive: true, ct));

        var byIsbn = new Dictionary<string, Book>(StringComparer.Ordinal);
        foreach (var book in books.Where(b => !string.IsNullOrEmpty(b.Isbn)))
            byIsbn.TryAdd(BookImportColumns.NormalizeIsbn(book.Isbn), book);

        var firstRowFor = new Dictionary<string, int>(StringComparer.Ordinal);
        var rows = new List<BookImportPreviewRowDto>();

        foreach (var (row, cellErrors) in query.Sheet.Rows)
        {
            var isbn = BookImportColumns.NormalizeIsbn(row.Isbn);
            var existing = isbn.Length > 0
                ? byIsbn.GetValueOrDefault(isbn)
                : books.FirstOrDefault(b => BookImportPlanner.SameTitleAndAuthor(b, row));

            var plan = BookImportPlanner.Plan(row, cellErrors, existing, categories, muhaqqiqs, timeProvider);

            // The same book twice in one file: the second row would undo the first.
            var key = BookImportPlanner.MatchKey(row);
            if (firstRowFor.TryGetValue(key, out var firstRow))
            {
                plan = plan with
                {
                    Status = BookImportStatus.Error,
                    Errors = [.. plan.Errors, $"الكتاب نفسه موجود في السطر {firstRow}. احذف أحدهما."]
                };
            }
            else
            {
                firstRowFor[key] = row.RowNumber;
            }

            rows.Add(new BookImportPreviewRowDto(
                row.RowNumber, plan.Status, existing?.Id, row.Title ?? existing?.Title ?? string.Empty,
                plan.Changes, plan.Errors, plan.Warnings, row));
        }

        var newMuhaqqiqs = query.Sheet.Rows
            .SelectMany(r => r.Row.Muhaqqiqs)
            .Select(n => n.Trim())
            .Where(n => n.Length > 0 && muhaqqiqs.Find(n) is null)
            .DistinctBy(Domain.Common.SearchNormalizer.Normalize)
            .Order()
            .ToList();

        return Result.Success(new BookImportPreviewDto(
            rows.Count,
            rows.Count(r => r.Status == BookImportStatus.New),
            rows.Count(r => r.Status == BookImportStatus.Update),
            rows.Count(r => r.Status == BookImportStatus.Unchanged),
            rows.Count(r => r.Status == BookImportStatus.Error),
            query.Sheet.Problems,
            newMuhaqqiqs,
            rows));
    }
}

/// The empty template, with today's categories in its dropdown.
public sealed record GetBookImportTemplateQuery : IQuery<byte[]>;

public sealed class GetBookImportTemplateQueryHandler(ICategoryRepository categoryRepository, IBookSpreadsheet spreadsheet)
    : IQueryHandler<GetBookImportTemplateQuery, byte[]>
{
    public async Task<Result<byte[]>> Handle(GetBookImportTemplateQuery query, CancellationToken ct)
    {
        var categories = CategoryIndex.Build(await categoryRepository.ListAsync(includeInactive: false, ct));
        return Result.Success(spreadsheet.CreateTemplate(categories.DisplayNames));
    }
}
