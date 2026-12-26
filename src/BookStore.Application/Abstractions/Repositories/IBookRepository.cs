using BookStore.Domain.Books;

namespace BookStore.Application.Abstractions.Repositories;

public interface IBookRepository
{
    Task<Book?> GetByIdAsync(int id, CancellationToken ct = default);

    /// <summary>
    /// Atomic conditional UPDATE — implemented in Infrastructure as
    /// ExecuteUpdateAsync, no load-then-save round trip. Only succeeds if
    /// (StockQuantity - ReservedQuantity) >= quantity at the moment the
    /// statement runs. This is what actually closes the double-sell race;
    /// everything upstream of this call is just orchestration.
    /// </summary>
    Task<bool> TryReserveStockAsync(int bookId, int quantity, CancellationToken ct = default);

    Task ReleaseReservationAsync(int bookId, int quantity, CancellationToken ct = default);

    Task ConfirmSaleAsync(int bookId, int quantity, CancellationToken ct = default);

    void Add(Book book);
    Task<IReadOnlyList<Book>> ListAsync(bool includeInactive, CancellationToken ct = default);
    /// `normalizedIsbn`: digits and X only. Stored ISBNs may contain hyphens.
    Task<Book?> FindByIsbnAsync(string normalizedIsbn, CancellationToken ct = default);

    /// A book with no ISBN and this title and author (ignoring diacritics and hamza forms).
    Task<Book?> FindWithoutIsbnAsync(string title, string author, CancellationToken ct = default);

    Task<bool> IsbnExistsAsync(string isbn, int? excludeBookId, CancellationToken ct = default);

    /// Returns sold-but-never-shipped units to stock (cancelling a paid order).
    Task RestockAsync(int bookId, int quantity, CancellationToken ct = default);
    Task<Book?> GetBySlugAsync(string slug, CancellationToken ct = default);
    Task<bool> SlugExistsAsync(string slug, CancellationToken ct = default);
    Task<IReadOnlyList<Book>> ListByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default);
    Task SetLowStockAlertedAsync(int bookId, DateTimeOffset? alertedAtUtc, CancellationToken ct = default);

    /// Tracked: for commands that change several books at once.
    Task<IReadOnlyList<Book>> ListForUpdateAsync(IReadOnlyCollection<int> ids, CancellationToken ct = default);

    Task<IReadOnlyList<Book>> ListEditionGroupAsync(int groupId, bool forUpdate, CancellationToken ct = default);

    /// Writes only the two search columns. No tracking and no RowVersion check,
    /// so a reindex never collides with customers reserving stock.
    Task SetSearchFieldsAsync(int bookId, string searchTitle, string searchText, CancellationToken ct = default);
}