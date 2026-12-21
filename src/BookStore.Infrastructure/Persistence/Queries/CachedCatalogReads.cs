using System.Globalization;
using BookStore.Application.Abstractions.Queries;
using BookStore.Domain.Books;
using BookStore.Infrastructure.Caching;
using Microsoft.Extensions.DependencyInjection;

namespace BookStore.Infrastructure.Persistence.Queries;

/// Caches filter counts and result pages. During a campaign most visitors open the
/// same few pages and type the same few words.
public sealed class CachedCatalogSearch(CatalogCache cache, IServiceScopeFactory scopes) : ICatalogSearch
{
    public Task<(IReadOnlyList<Book> Items, int TotalCount)> SearchAsync(
        CatalogSearchFilter filter, CancellationToken ct = default) =>
        // The phrase is in the key too: word order doesn't change which books match,
        // but it does change their ranking.
        cache.GetOrCreateAsync(
            $"books|{CatalogCacheKeys.For(filter)}|{filter.Phrase}|{filter.Sort}|{filter.Page}|{filter.PageSize}",
            CatalogCache.BooksLifetime,
            () => InOwnScopeAsync(search => search.SearchAsync(filter)), ct,
            sizeOf: result => result.Items.Count);

    public Task<CatalogFacetCounts> GetFacetsAsync(CatalogSearchFilter filter, CancellationToken ct = default) =>
        // Sort and page don't change the counts, so they aren't in the key.
        cache.GetOrCreateAsync(
            $"facets|{CatalogCacheKeys.For(filter)}",
            CatalogCache.CountsLifetime,
            () => InOwnScopeAsync(search => search.GetFacetsAsync(filter)), ct);

    private async Task<T> InOwnScopeAsync<T>(Func<CatalogSearch, Task<T>> read)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<CatalogSearch>());
    }
}

/// Counts per category and muhaqqiq (home tiles, menus). Admin screens count
/// hidden books too and always read fresh.
public sealed class CachedCatalogQueries(CatalogQueries inner, CatalogCache cache, IServiceScopeFactory scopes) : ICatalogQueries
{
    public Task<IReadOnlyDictionary<int, int>> CountBooksPerCategoryAsync(
        bool activeBooksOnly, CancellationToken ct = default) =>
        activeBooksOnly
            ? cache.GetOrCreateAsync("category-counts", CatalogCache.CountsLifetime,
                () => InOwnScopeAsync(q => q.CountBooksPerCategoryAsync(true)), ct)
            : inner.CountBooksPerCategoryAsync(false, ct);

    public Task<IReadOnlyDictionary<int, int>> CountBooksPerMuhaqqiqAsync(
        bool activeBooksOnly, CancellationToken ct = default) =>
        activeBooksOnly
            ? cache.GetOrCreateAsync("muhaqqiq-counts", CatalogCache.CountsLifetime,
                () => InOwnScopeAsync(q => q.CountBooksPerMuhaqqiqAsync(true)), ct)
            : inner.CountBooksPerMuhaqqiqAsync(false, ct);

    private async Task<T> InOwnScopeAsync<T>(Func<CatalogQueries, Task<T>> read)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<CatalogQueries>());
    }
}

public static class CatalogCacheKeys
{
    /// Everything that decides WHICH books match. The same filters picked in a
    /// different order give the same key.
    public static string For(CatalogSearchFilter f) => string.Join('|',
        // Words can't contain separators: normalisation keeps letters and digits only.
        string.Join(' ', f.Terms.Select(t => t.Text).Order(StringComparer.Ordinal)),
        Ids(f.CategoryIds),
        Ids(f.MuhaqqiqIds),
        Ids(f.Levels?.Select(l => (int)l)),
        Number(f.MinPrice), Number(f.MaxPrice),
        f.MinVolumes, f.MaxVolumes,
        f.InStockOnly, f.InstallmentsOnly, f.OnSaleOnly,
        (int?)f.Badge);

    // null (no filter) and empty (matches nothing) are different searches.
    private static string Ids(IEnumerable<int>? ids) => ids is null ? "*" : string.Join(',', ids.Distinct().Order());

    // 100 and 100.00 are the same price.
    private static string? Number(decimal? value) => value?.ToString("0.####", CultureInfo.InvariantCulture);
}
