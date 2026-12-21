namespace BookStore.Application.Abstractions.Queries;

/// Slugs of everything publicly visible, for the sitemap.
public interface ISitemapQueries
{
    Task<int> CountBooksAsync(CancellationToken ct = default);

    /// Ordered by id, so a book stays in the same file as the catalog grows.
    Task<IReadOnlyList<string>> ListBookSlugsAsync(int skip, int take, CancellationToken ct = default);

    Task<IReadOnlyList<string>> ListCategorySlugsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListMuhaqqiqSlugsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListReadingPathSlugsAsync(CancellationToken ct = default);
}
