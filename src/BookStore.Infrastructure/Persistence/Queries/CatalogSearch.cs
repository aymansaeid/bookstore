using BookStore.Application.Abstractions.Queries;
using BookStore.Domain.Books;
using BookStore.Domain.Orders;
using BookStore.Domain.Reviews;
using Microsoft.EntityFrameworkCore;

namespace BookStore.Infrastructure.Persistence.Queries;

public sealed class CatalogSearch(BookStoreDbContext dbContext, FullTextSupport fullText, TimeProvider timeProvider)
    : ICatalogSearch
{
    private bool _useFullText;

    private static readonly OrderStatus[] SoldStatuses = [OrderStatus.Paid, OrderStatus.Shipped, OrderStatus.Delivered];
    private static readonly TimeSpan BestsellerWindow = TimeSpan.FromDays(90);

    /// Which filter a facet leaves out, so its counts show what the customer
    /// WOULD get by changing that one filter.
    private enum FacetExclusion { None, Category, Muhaqqiq, Level, Price, InStock }

    public async Task<(IReadOnlyList<Book> Items, int TotalCount)> SearchAsync(
        CatalogSearchFilter filter, CancellationToken ct = default)
    {
        await ChooseSearchMethodAsync(filter, ct);
        var query = Filtered(filter, FacetExclusion.None);

        var totalCount = await query.CountAsync(ct);

        // Ids first, then the books. Loading books takes one query per child table
        // (images, translations...), and each would repeat the filter and sort.
        var ids = await SortedIds(query, filter)
            .Skip((filter.Page - 1) * filter.PageSize)
            .Take(filter.PageSize)
            .ToListAsync(ct);

        if (ids.Count == 0)
            return ([], totalCount);

        var books = await dbContext.Books.AsNoTracking().Where(b => ids.Contains(b.Id)).ToDictionaryAsync(b => b.Id, ct);

        // A book deleted between the two queries is simply left out.
        return (ids.Where(books.ContainsKey).Select(id => books[id]).ToList(), totalCount);
    }

    public async Task<CatalogFacetCounts> GetFacetsAsync(CatalogSearchFilter filter, CancellationToken ct = default)
    {
        await ChooseSearchMethodAsync(filter, ct);

        var categories = await Filtered(filter, FacetExclusion.Category)
            .Where(b => b.CategoryId != null)
            .GroupBy(b => b.CategoryId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);

        var muhaqqiqs = await Filtered(filter, FacetExclusion.Muhaqqiq)
            .SelectMany(b => b.Muhaqqiqs)
            .GroupBy(link => link.MuhaqqiqId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => x.Count, ct);

        var levels = await Filtered(filter, FacetExclusion.Level)
            .Where(b => b.Level != null)
            .GroupBy(b => b.Level!.Value)
            .Select(g => new { Level = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Level, x => x.Count, ct);

        // Bounds for the price slider, from results that ignore the current
        // price selection (otherwise the slider could never widen again).
        var prices = await Filtered(filter, FacetExclusion.Price)
            .GroupBy(_ => 1)
            .Select(g => new { Min = g.Min(b => (decimal?)b.Price.Amount), Max = g.Max(b => (decimal?)b.Price.Amount) })
            .FirstOrDefaultAsync(ct);

        var inStock = await Filtered(filter, FacetExclusion.InStock)
            .CountAsync(b => b.StockQuantity - b.ReservedQuantity > 0, ct);

        return new CatalogFacetCounts(categories, muhaqqiqs, levels, prices?.Min, prices?.Max, inStock);
    }

    private IQueryable<Book> Filtered(CatalogSearchFilter f, FacetExclusion exclude)
    {
        var query = dbContext.Books.AsNoTracking().Where(b => b.IsActive);

        // Every word must match: in the book's own text, OR through a
        // category or muhaqqiq whose name contains it.
        foreach (var term in f.Terms)
        {
            query = Matching(query, term);
        }

        if (exclude != FacetExclusion.Category && f.CategoryIds is { Count: > 0 } categoryFilter)
            query = query.Where(b => b.CategoryId != null && categoryFilter.Contains(b.CategoryId.Value));

        if (exclude != FacetExclusion.Muhaqqiq && f.MuhaqqiqIds is { Count: > 0 } muhaqqiqFilter)
            query = query.Where(b => b.Muhaqqiqs.Any(link => muhaqqiqFilter.Contains(link.MuhaqqiqId)));

        if (exclude != FacetExclusion.Level && f.Levels is { Count: > 0 } levels)
            query = query.Where(b => b.Level != null && levels.Contains(b.Level.Value));

        if (exclude != FacetExclusion.Price)
        {
            if (f.MinPrice is { } min)
                query = query.Where(b => b.Price.Amount >= min);
            if (f.MaxPrice is { } max)
                query = query.Where(b => b.Price.Amount <= max);
        }

        // A book with no volume count is a single volume.
        if (f.MinVolumes is { } minVolumes)
            query = query.Where(b => (b.Volumes ?? 1) >= minVolumes);
        if (f.MaxVolumes is { } maxVolumes)
            query = query.Where(b => (b.Volumes ?? 1) <= maxVolumes);

        if (exclude != FacetExclusion.InStock && f.InStockOnly)
            query = query.Where(b => b.StockQuantity - b.ReservedQuantity > 0);

        if (f.InstallmentsOnly)
            query = query.Where(b => b.InstallmentsAllowed);

        if (f.OnSaleOnly)
            query = query.Where(b => b.CompareAtPrice != null && b.CompareAtPrice > b.Price.Amount);

        if (f.Badge is { } badge)
            query = query.Where(b => (b.Badges & badge) == badge);

        return query;
    }

    private async Task ChooseSearchMethodAsync(CatalogSearchFilter filter, CancellationToken ct) =>
        _useFullText = filter.Terms.Count > 0 && await fullText.IsAvailableAsync(dbContext, ct);

    private IQueryable<Book> Matching(IQueryable<Book> query, SearchTerm term)
    {
        var categoryIds = term.MatchingCategoryIds;
        var muhaqqiqIds = term.MatchingMuhaqqiqIds;

        if (_useFullText)
        {
            var condition = FullTextTerm.For(term.Text);

            // Most words match no category or muhaqqiq name. A lone CONTAINS lets
            // SQL Server start from the few matching books instead of all of them.
            if (categoryIds.Count == 0 && muhaqqiqIds.Count == 0)
                return query.Where(b => EF.Functions.Contains(b.SearchText, condition));

            return query.Where(b =>
                EF.Functions.Contains(b.SearchText, condition)
                || (b.CategoryId != null && categoryIds.Contains(b.CategoryId.Value))
                || b.Muhaqqiqs.Any(link => muhaqqiqIds.Contains(link.MuhaqqiqId)));
        }

        var text = term.Text;
        return query.Where(b =>
            b.SearchText.Contains(text)
            || (b.CategoryId != null && categoryIds.Contains(b.CategoryId.Value))
            || b.Muhaqqiqs.Any(link => muhaqqiqIds.Contains(link.MuhaqqiqId)));
    }

    private IQueryable<int> SortedIds(IQueryable<Book> query, CatalogSearchFilter f)
    {
        // Id is the final tie-breaker everywhere: without it, books with equal sort
        // values can shuffle between pages and appear twice or not at all.
        switch (f.Sort)
        {
            case CatalogSort.Newest:
                return query.OrderByDescending(b => b.Id).Select(b => b.Id);

            case CatalogSort.PriceAsc:
                return query.OrderBy(b => b.Price.Amount).ThenBy(b => b.Id).Select(b => b.Id);

            case CatalogSort.PriceDesc:
                return query.OrderByDescending(b => b.Price.Amount).ThenBy(b => b.Id).Select(b => b.Id);

            case CatalogSort.TopRated:
                var ratings = dbContext.Reviews
                    .Where(r => r.Status == ReviewStatus.Approved)
                    .GroupBy(r => r.BookId)
                    .Select(g => new { BookId = g.Key, Average = g.Average(r => (double?)r.Rating), Count = g.Count() });

                return query
                    .LeftJoin(ratings, b => b.Id, r => r.BookId, (b, r) => new
                    {
                        b.Id,
                        Average = (double?)r!.Average ?? 0,
                        Count = (int?)r.Count ?? 0
                    })
                    .OrderByDescending(x => x.Average).ThenByDescending(x => x.Count).ThenBy(x => x.Id)
                    .Select(x => x.Id);
        }

        // Bestselling, or Relevance, where sales break ties. Sales are summed once
        // for the whole catalog, not once per book.
        var soldSince = timeProvider.GetUtcNow() - BestsellerWindow;
        var sales = dbContext.Orders
            .Where(o => SoldStatuses.Contains(o.Status) && o.PaidAtUtc >= soldSince)
            .SelectMany(o => o.Lines)
            .GroupBy(l => l.BookId)
            .Select(g => new { BookId = g.Key, Units = g.Sum(l => l.Quantity) });

        var ranked = query.LeftJoin(sales, b => b.Id, s => s.BookId, (b, s) => new
        {
            b.Id,
            b.SearchTitle,
            Units = (int?)s!.Units ?? 0
        });

        if (f.Sort == CatalogSort.Relevance && f.Phrase is { } phrase)
        {
            return ranked
                .OrderByDescending(x =>
                    x.SearchTitle == phrase ? 4
                    : x.SearchTitle.StartsWith(phrase) ? 3
                    : x.SearchTitle.Contains(phrase) ? 2
                    : 1)
                .ThenByDescending(x => x.Units).ThenBy(x => x.Id)
                .Select(x => x.Id);
        }

        return ranked.OrderByDescending(x => x.Units).ThenBy(x => x.Id).Select(x => x.Id);
    }
}
