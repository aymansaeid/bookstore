using BookStore.Application.Abstractions;
using BookStore.Application.Abstractions.Auditing;
using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Abstractions.Repositories;
using BookStore.Application.Common;
using BookStore.Domain.Books;
using BookStore.Domain.Catalog;
using BookStore.Domain.Common;
using BookStore.Domain.Inventory;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Books.Import;

public enum BookImportOutcome
{
    Created,
    Updated,
    Unchanged,
    Failed
}

public sealed record BookImportRowResultDto(int RowNumber, BookImportOutcome Outcome, int? BookId, string Title, string? Error);

/// Imports one row: a new book, or changes to the book with that ISBN. All or
/// nothing per row: a book never ends up half imported.
public sealed record ImportBookRowCommand(BookImportRow Row) : ICommand<BookImportRowResultDto>, IAuditableCommand
{
    public string AuditEntityType => "Book";
    public string? AuditEntityId => string.IsNullOrWhiteSpace(Row.Isbn) ? Row.Title : Row.Isbn;
}

public sealed class ImportBookRowCommandHandler(
    IBookRepository bookRepository,
    ICategoryRepository categoryRepository,
    IMuhaqqiqRepository muhaqqiqRepository,
    IStockMovementRepository stockMovementRepository,
    ICurrentActor currentActor,
    IUnitOfWork unitOfWork,
    IOptions<StoreOptions> storeOptions,
    TimeProvider timeProvider)
    : ICommandHandler<ImportBookRowCommand, BookImportRowResultDto>
{
    private const string LedgerNote = "استيراد من Excel";
    private const int MaxSlugAttempts = 50;

    public async Task<Result<BookImportRowResultDto>> Handle(ImportBookRowCommand command, CancellationToken ct)
    {
        var row = command.Row;
        var isbn = BookImportColumns.NormalizeIsbn(row.Isbn);

        var existing = isbn.Length > 0
            ? await bookRepository.FindByIsbnAsync(isbn, ct)
            : await bookRepository.FindWithoutIsbnAsync(row.Title ?? string.Empty, row.Author ?? string.Empty, ct);

        var plan = BookImportPlanner.Plan(
            row, [], existing,
            CategoryIndex.Build(await categoryRepository.ListAsync(includeInactive: true, ct)),
            MuhaqqiqIndex.Build(await muhaqqiqRepository.ListAsync(includeInactive: true, ct)),
            timeProvider);

        if (plan.Status == BookImportStatus.Error)
            return Result.Failure<BookImportRowResultDto>(Error.Validation("Import.InvalidRow", string.Join(" ", plan.Errors)));

        if (plan.Status == BookImportStatus.Unchanged)
            return Result.Success(new BookImportRowResultDto(row.RowNumber, BookImportOutcome.Unchanged, existing!.Id, existing.Title, null));

        await using var transaction = await unitOfWork.BeginTransactionAsync(ct);

        var muhaqqiqIds = plan.Muhaqqiqs is null ? null : await EnsureMuhaqqiqsAsync(plan.Muhaqqiqs, ct);

        Book book;
        BookImportOutcome outcome;

        if (existing is null)
        {
            book = Book.Create(
                row.Title!, row.Subtitle, row.Author!, await UniqueBookSlugAsync(row.Title!, isbn, ct), isbn,
                row.Description ?? string.Empty, row.Format ?? BookImportPlanner.DefaultFormat, row.PageCount!.Value,
                row.Language ?? BookImportPlanner.DefaultLanguage, row.Publisher, Year(row.PublicationYear),
                BookDimensions.Create(
                    row.WeightGrams ?? BookImportPlanner.DefaultWeightGrams, row.HeightMm ?? BookImportPlanner.DefaultHeightMm,
                    row.WidthMm ?? BookImportPlanner.DefaultWidthMm, row.DepthMm ?? BookImportPlanner.DefaultDepthMm),
                Money.From(row.Price!.Value, storeOptions.Value.Currency),
                row.Stock!.Value);

            bookRepository.Add(book);
            await unitOfWork.SaveChangesAsync(ct);

            if (book.StockQuantity > 0)
                stockMovementRepository.Add(StockMovement.Create(
                    book.Id, book.StockQuantity, StockMovementReason.InitialStock, LedgerNote, adminUserId: currentActor.AdminUserId));

            book.SetMerchandising(row.Level, row.Volumes, row.CompareAtPrice, row.InstallmentsAllowed ?? false, [], BookBadges.None, null);
            outcome = BookImportOutcome.Created;
        }
        else
        {
            book = existing;

            book.UpdateDetails(
                row.Title ?? book.Title, row.Subtitle ?? book.Subtitle, row.Author ?? book.Author,
                row.Description ?? book.Description, row.Format ?? book.Format, row.PageCount ?? book.PageCount,
                row.Language ?? book.Language, row.Publisher ?? book.Publisher,
                row.PublicationYear is { } year ? Year(year) : book.PublicationDate,
                BookDimensions.Create(
                    row.WeightGrams ?? book.Dimensions.WeightGrams, row.HeightMm ?? book.Dimensions.HeightMm,
                    row.WidthMm ?? book.Dimensions.WidthMm, row.DepthMm ?? book.Dimensions.DepthMm));

            // The old discount first: the domain refuses a price at or above it.
            var compareAt = row.CompareAtPrice ?? (plan.DropOldCompareAtPrice ? null : book.CompareAtPrice);
            if (plan.DropOldCompareAtPrice)
                SetMerchandising(book, null, row);

            if (row.Price is { } price && price != book.Price.Amount)
                book.UpdatePrice(Money.From(price, book.Price.Currency));

            SetMerchandising(book, compareAt, row);

            if (row.Stock is { } stock && stock != book.StockQuantity)
            {
                var delta = stock - book.StockQuantity;
                book.SetStockQuantity(stock);
                stockMovementRepository.Add(StockMovement.Create(
                    book.Id, delta, StockMovementReason.ManualAdjustment, LedgerNote, adminUserId: currentActor.AdminUserId));
            }

            outcome = BookImportOutcome.Updated;
        }

        if (plan.CategoryId != book.CategoryId || muhaqqiqIds is not null)
            book.SetTaxonomy(plan.CategoryId, muhaqqiqIds ?? book.OrderedMuhaqqiqIds);

        if (row.Visible is { } visible && visible != book.IsActive)
        {
            if (visible) book.Activate();
            else book.Deactivate();
        }

        await unitOfWork.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);

        return Result.Success(new BookImportRowResultDto(row.RowNumber, outcome, book.Id, book.Title, null));
    }

    private static void SetMerchandising(Book book, decimal? compareAt, BookImportRow row) =>
        book.SetMerchandising(
            row.Level ?? book.Level, row.Volumes ?? book.Volumes, compareAt, row.InstallmentsAllowed ?? book.InstallmentsAllowed,
            book.Highlights, book.Badges, book.EditionLabel);

    private static DateOnly? Year(int? year) => year is { } y ? new DateOnly(y, 1, 1) : null;

    private async Task<IReadOnlyList<int>> EnsureMuhaqqiqsAsync(IReadOnlyList<MuhaqqiqRef> refs, CancellationToken ct)
    {
        var ids = new List<int>();
        foreach (var muhaqqiq in refs)
        {
            if (muhaqqiq.Id is { } id)
            {
                ids.Add(id);
                continue;
            }

            var created = Muhaqqiq.Create(muhaqqiq.Name, await UniqueMuhaqqiqSlugAsync(muhaqqiq.Name, ct), null, [], false, 0);
            muhaqqiqRepository.Add(created);
            await unitOfWork.SaveChangesAsync(ct);
            ids.Add(created.Id);
        }
        return ids;
    }

    /// Heritage titles repeat across editions ("فتح الباري" from two publishers):
    /// the second one gets the ISBN's end, or a number, added to its address.
    private async Task<Slug> UniqueBookSlugAsync(string title, string isbn, CancellationToken ct)
    {
        foreach (var candidate in SlugCandidates(title, isbn.Length >= 4 ? isbn[^4..] : null))
            if (!await bookRepository.SlugExistsAsync(candidate.Value, ct))
                return candidate;

        throw new InvalidOperationException($"No free address for '{title}'.");
    }

    private async Task<Slug> UniqueMuhaqqiqSlugAsync(string name, CancellationToken ct)
    {
        foreach (var candidate in SlugCandidates(name, null))
            if (!await muhaqqiqRepository.SlugExistsAsync(candidate.Value, ct))
                return candidate;

        throw new InvalidOperationException($"No free address for muhaqqiq '{name}'.");
    }

    private static IEnumerable<Slug> SlugCandidates(string text, string? suffix)
    {
        Slug? baseSlug = null;
        try { baseSlug = Slug.Create(text); } catch (ArgumentException) { }

        // A name with no usable letters still needs an address.
        var stem = baseSlug?.Value ?? "book";
        if (baseSlug is not null)
            yield return baseSlug;
        if (suffix is not null)
            yield return Slug.Create($"{stem}-{suffix}");
        for (var i = 2; i <= MaxSlugAttempts; i++)
            yield return Slug.Create($"{stem}-{i}");
    }
}
