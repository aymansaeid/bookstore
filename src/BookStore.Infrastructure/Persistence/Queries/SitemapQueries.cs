using BookStore.Application.Abstractions.Queries;
using BookStore.Domain.Books;
using Microsoft.EntityFrameworkCore;

namespace BookStore.Infrastructure.Persistence.Queries;

public sealed class SitemapQueries(BookStoreDbContext dbContext) : ISitemapQueries
{
    public Task<int> CountBooksAsync(CancellationToken ct = default) =>
        dbContext.Books.CountAsync(b => b.IsActive, ct);

    public Task<IReadOnlyList<string>> ListBookSlugsAsync(int skip, int take, CancellationToken ct = default) =>
        SlugsAsync(dbContext.Books.Where(b => b.IsActive).OrderBy(b => b.Id).Skip(skip).Take(take).Select(b => b.Slug), ct);

    /// A subcategory of a hidden category has no page of its own either.
    public Task<IReadOnlyList<string>> ListCategorySlugsAsync(CancellationToken ct = default) =>
        SlugsAsync(dbContext.Categories
            .Where(c => c.IsActive && (c.ParentId == null || dbContext.Categories.Any(p => p.Id == c.ParentId && p.IsActive)))
            .OrderBy(c => c.Id).Select(c => c.Slug), ct);

    public Task<IReadOnlyList<string>> ListMuhaqqiqSlugsAsync(CancellationToken ct = default) =>
        SlugsAsync(dbContext.Muhaqqiqs.Where(m => m.IsActive).OrderBy(m => m.Id).Select(m => m.Slug), ct);

    public Task<IReadOnlyList<string>> ListReadingPathSlugsAsync(CancellationToken ct = default) =>
        SlugsAsync(dbContext.ReadingPaths.Where(p => p.IsActive).OrderBy(p => p.Id).Select(p => p.Slug), ct);

    private static async Task<IReadOnlyList<string>> SlugsAsync(IQueryable<Slug> query, CancellationToken ct) =>
        (await query.ToListAsync(ct)).Select(s => s.Value).ToList();
}
