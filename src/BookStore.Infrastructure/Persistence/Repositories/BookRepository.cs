using BookStore.Application.Abstractions.Repositories;
using BookStore.Domain.Books;
using BookStore.Domain.Common;
using Microsoft.EntityFrameworkCore;

namespace BookStore.Infrastructure.Persistence.Repositories;

public sealed class BookRepository(BookStoreDbContext dbContext) : IBookRepository
{

    public async Task<bool> TryReserveStockAsync(int bookId, int quantity, CancellationToken ct = default)
    {
        // This is the fix from the very first audit: one atomic UPDATE, not
        // load-then-save. Two guests racing for the last copy both run this
        // statement; SQL Server serializes the row write, so only one can
        // possibly match the WHERE clause. The other gets 0 rows affected —
        // no exception, no partial state, just "you lost the race."
        var rowsAffected = await dbContext.Books
          .Where(b => b.Id == bookId && b.IsActive && (b.StockQuantity - b.ReservedQuantity) >= quantity)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.ReservedQuantity, b => b.ReservedQuantity + quantity), ct);

        return rowsAffected == 1;
    }

    public async Task ReleaseReservationAsync(int bookId, int quantity, CancellationToken ct = default)
    {
        await dbContext.Books
            .Where(b => b.Id == bookId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.ReservedQuantity, b => b.ReservedQuantity - quantity), ct);
    }

    public async Task ConfirmSaleAsync(int bookId, int quantity, CancellationToken ct = default)
    {
        await dbContext.Books
            .Where(b => b.Id == bookId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.ReservedQuantity, b => b.ReservedQuantity - quantity)
                .SetProperty(b => b.StockQuantity, b => b.StockQuantity - quantity), ct);
    }

    public void Add(Book book) => dbContext.Books.Add(book);

    public async Task<Book?> FindByIsbnAsync(string normalizedIsbn, CancellationToken ct = default)
    {
        var id = await dbContext.Books
            .Where(b => b.Isbn.Replace("-", "").Replace(" ", "") == normalizedIsbn)
            .Select(b => b.Id)
            .FirstOrDefaultAsync(ct);

        return id == 0 ? null : await GetByIdAsync(id, ct);
    }

    public async Task<Book?> FindWithoutIsbnAsync(string title, string author, CancellationToken ct = default)
    {
        var searchTitle = SearchNormalizer.Normalize(title);
        if (searchTitle.Length == 0)
            return null;

        var candidates = await dbContext.Books
            .Where(b => (b.Isbn == null || b.Isbn == "") && b.SearchTitle.StartsWith(searchTitle))
            .Select(b => new { b.Id, b.Title, b.Author })
            .ToListAsync(ct);

        var match = candidates.FirstOrDefault(c =>
            SearchNormalizer.Normalize(c.Title) == searchTitle
            && SearchNormalizer.Normalize(c.Author) == SearchNormalizer.Normalize(author));

        return match is null ? null : await GetByIdAsync(match.Id, ct);
    }

    public Task<bool> IsbnExistsAsync(string isbn, int? excludeBookId, CancellationToken ct = default) =>
        dbContext.Books.AnyAsync(b => b.Isbn == isbn && (excludeBookId == null || b.Id != excludeBookId), ct);
    public async Task RestockAsync(int bookId, int quantity, CancellationToken ct = default) =>
        await dbContext.Books
            .Where(b => b.Id == bookId)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(b => b.StockQuantity, b => b.StockQuantity + quantity), ct);
    public Task<Book?> GetByIdAsync(int id, CancellationToken ct = default) =>
    dbContext.Books.Include(b => b.Images).FirstOrDefaultAsync(b => b.Id == id, ct);

    public Task<Book?> GetBySlugAsync(string slug, CancellationToken ct = default) =>
        dbContext.Books.Include(b => b.Images).FirstOrDefaultAsync(b => b.Slug == Slug.Create(slug), ct);

    public Task<bool> SlugExistsAsync(string slug, CancellationToken ct = default) =>
        dbContext.Books.AnyAsync(b => b.Slug == Slug.Create(slug), ct);

    public async Task<IReadOnlyList<Book>> ListAsync(bool includeInactive, CancellationToken ct = default) =>
        await dbContext.Books
            .AsNoTracking()
            .Include(b => b.Images)
            .Where(b => includeInactive || b.IsActive)
            .OrderBy(b => b.Title)
            .ToListAsync(ct);
    public async Task<IReadOnlyList<Book>> ListByIdsAsync(
    IReadOnlyCollection<int> ids, CancellationToken ct = default) =>
    await dbContext.Books
        .AsNoTracking()
        .Include(b => b.Images)
        .Where(b => ids.Contains(b.Id))
        .ToListAsync(ct);

    // BookRepository
    // ExecuteUpdate, not a tracked save: the scan must never collide with a
    // customer reservation over the RowVersion, and it only touches this one column.
    public async Task SetLowStockAlertedAsync(int bookId, DateTimeOffset? alertedAtUtc, CancellationToken ct = default) =>
        await dbContext.Books
            .Where(b => b.Id == bookId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(b => b.LowStockAlertedAtUtc, alertedAtUtc), ct);

    public async Task<IReadOnlyList<Book>> ListForUpdateAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default) =>
    ids.Count == 0
        ? []
        : await dbContext.Books.Include(b => b.Images).Where(b => ids.Contains(b.Id)).ToListAsync(ct);

    public async Task<IReadOnlyList<Book>> ListEditionGroupAsync(int groupId, bool forUpdate, CancellationToken ct = default)
    {
        var query = dbContext.Books.Include(b => b.Images).Where(b => b.EditionGroupId == groupId);

        if (!forUpdate)
            query = query.AsNoTracking();

        return await query.ToListAsync(ct);
    }
    public async Task SetSearchFieldsAsync(int bookId, string searchTitle, string searchText, CancellationToken ct = default) =>
    await dbContext.Books
        .Where(b => b.Id == bookId)
        .ExecuteUpdateAsync(setters => setters
            .SetProperty(b => b.SearchTitle, searchTitle)
            .SetProperty(b => b.SearchText, searchText), ct);
}