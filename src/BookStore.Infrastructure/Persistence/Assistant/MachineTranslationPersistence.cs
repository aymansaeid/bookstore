using BookStore.Application.Books.MachineTranslation;
using BookStore.Application.Common;
using BookStore.Domain.Assistant;
using BookStore.Domain.Books;
using BookStore.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookStore.Infrastructure.Persistence.Assistant;

public sealed class AiUsageEntryConfiguration : IEntityTypeConfiguration<AiUsageEntry>
{
    public void Configure(EntityTypeBuilder<AiUsageEntry> builder)
    {
        builder.ToTable("AiUsageEntries");
        builder.HasKey(e => e.Id);
        builder.Property(e => e.Feature).HasMaxLength(AiUsageEntry.MaxFeatureLength).IsRequired();
        builder.Property(e => e.Reference).HasMaxLength(AiUsageEntry.MaxReferenceLength).IsRequired();
        builder.Property(e => e.CostUsd).HasPrecision(18, 6);
        builder.HasIndex(e => new { e.Feature, e.CreatedAtUtc });
    }
}

public sealed class BookTranslationDraftConfiguration : IEntityTypeConfiguration<BookTranslationDraft>
{
    public void Configure(EntityTypeBuilder<BookTranslationDraft> builder)
    {
        builder.ToTable("BookTranslationDrafts");
        builder.HasKey(d => d.Id);

        builder.Property(d => d.Language).HasConversion<string>().HasMaxLength(5).IsRequired();
        builder.Property(d => d.Status).HasConversion<string>().HasMaxLength(20).IsRequired();

        builder.Property(d => d.Title).HasMaxLength(BookTranslation.MaxTitleLength);
        builder.Property(d => d.Subtitle).HasMaxLength(BookTranslation.MaxSubtitleLength);
        builder.Property(d => d.Author).HasMaxLength(BookTranslation.MaxAuthorLength);
        builder.Property(d => d.Description).HasMaxLength(BookTranslation.MaxDescriptionLength);
        builder.Property(d => d.EditionLabel).HasMaxLength(Book.MaxEditionLabelLength);
        builder.PrimitiveCollection(d => d.Highlights)
            .HasField("_highlights")
            .UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Property(d => d.SourceHash).HasMaxLength(BookTranslationDraft.SourceHashLength);
        builder.Property(d => d.LastError).HasMaxLength(BookTranslationDraft.MaxErrorLength);
        builder.Property(d => d.CostUsd).HasPrecision(18, 6);
        builder.Property(d => d.RowVersion).IsRowVersion();

        builder.HasOne<Book>().WithMany().HasForeignKey(d => d.BookId).OnDelete(DeleteBehavior.Cascade);

        // One live draft per book and language; closed ones are history.
        builder.HasIndex(d => new { d.BookId, d.Language })
            .IsUnique()
            .HasFilter("[Status] IN ('Pending', 'Ready', 'Failed')");
        builder.HasIndex(d => new { d.Status, d.Id });

        builder.Ignore(d => d.IsLive);
    }
}

public sealed class AiUsageLedger(BookStoreDbContext dbContext) : IAiUsageLedger
{
    public void Add(AiUsageEntry entry) => dbContext.AiUsageEntries.Add(entry);

    public async Task<decimal> GetCostSinceAsync(string feature, DateTimeOffset fromUtc, CancellationToken ct = default) =>
        await dbContext.AiUsageEntries.AsNoTracking()
            .Where(e => e.Feature == feature && e.CreatedAtUtc >= fromUtc)
            .SumAsync(e => (decimal?)e.CostUsd, ct) ?? 0m;
}

public sealed class BookTranslationDraftRepository(BookStoreDbContext dbContext) : IBookTranslationDraftRepository
{
    private static readonly BookTranslationDraftStatus[] LiveStatuses =
        [BookTranslationDraftStatus.Pending, BookTranslationDraftStatus.Ready, BookTranslationDraftStatus.Failed];

    public Task<BookTranslationDraft?> GetByIdAsync(int id, CancellationToken ct = default) =>
        dbContext.BookTranslationDrafts.FirstOrDefaultAsync(d => d.Id == id, ct);

    public async Task<IReadOnlyList<BookTranslationDraft>> ListLiveAsync(
        IReadOnlyCollection<int>? bookIds, CancellationToken ct = default)
    {
        var query = dbContext.BookTranslationDrafts.Where(d => LiveStatuses.Contains(d.Status));
        if (bookIds is not null)
            query = query.Where(d => bookIds.Contains(d.BookId));

        return await query.ToListAsync(ct);
    }

    public Task<BookTranslationDraft?> GetNextPendingAsync(CancellationToken ct = default) =>
        dbContext.BookTranslationDrafts
            .Where(d => d.Status == BookTranslationDraftStatus.Pending)
            .OrderBy(d => d.Id)
            .FirstOrDefaultAsync(ct);

    /// Only drafts bulk apply may take: the book lacks that language, or Overwrite was asked.
    /// Filtering here keeps skipped drafts from filling every batch.
    public async Task<IReadOnlyList<BookTranslationDraft>> ListReadyAsync(int max, CancellationToken ct = default) =>
        await dbContext.BookTranslationDrafts
            .Where(d => d.Status == BookTranslationDraftStatus.Ready)
            .Where(d => d.Overwrite || !dbContext.Books.Any(b =>
                b.Id == d.BookId && b.Translations.Any(t => t.Language == d.Language)))
            .OrderBy(d => d.Id)
            .Take(max)
            .ToListAsync(ct);

    public void Add(BookTranslationDraft draft) => dbContext.BookTranslationDrafts.Add(draft);
}

public sealed class BookTranslationDraftQueries(BookStoreDbContext dbContext) : IBookTranslationDraftQueries
{
    private IQueryable<BookTranslationDraft> Drafts => dbContext.BookTranslationDrafts.AsNoTracking();

    public async Task<PagedResult<BookTranslationDraftDto>> ListAsync(
        BookTranslationDraftStatus? status, Language? language, int? bookId, int page, int pageSize,
        CancellationToken ct = default)
    {
        var query = Drafts;
        if (status is { } s)
            query = query.Where(d => d.Status == s);
        if (language is { } l)
            query = query.Where(d => d.Language == l);
        if (bookId is { } id)
            query = query.Where(d => d.BookId == id);

        var total = await query.CountAsync(ct);
        var drafts = await query
            .OrderByDescending(d => d.Id)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(ct);

        // At most one page of books, to show the title and whether the Arabic changed.
        var bookIds = drafts.Select(d => d.BookId).Distinct().ToList();
        var books = await dbContext.Books.AsNoTracking()
            .Where(b => bookIds.Contains(b.Id))
            .ToDictionaryAsync(b => b.Id, ct);
        var hashes = books.ToDictionary(kv => kv.Key, kv => BookSourceText.From(kv.Value).Hash());

        var items = drafts.Select(d =>
        {
            books.TryGetValue(d.BookId, out var book);
            var sourceChanged = d.SourceHash is not null && hashes.TryGetValue(d.BookId, out var h) && h != d.SourceHash;

            return new BookTranslationDraftDto(
                d.Id, d.BookId, book?.Title ?? string.Empty, d.Language.Code(), d.Status, d.Overwrite,
                d.Title, d.Subtitle, d.Author, d.Description, d.EditionLabel, d.Highlights.ToList(),
                sourceChanged, book?.TranslationFor(d.Language) is not null,
                d.Attempts, d.LastError, d.CostUsd,
                d.CreatedAtUtc, d.TranslatedAtUtc, d.ClosedAtUtc);
        }).ToList();

        return new PagedResult<BookTranslationDraftDto>(items, page, pageSize, total);
    }

    public async Task<BookTranslationDraftCounts> CountAsync(DateTimeOffset monthStartUtc, CancellationToken ct = default)
    {
        var live = await Drafts
            .Where(d => d.Status == BookTranslationDraftStatus.Pending
                        || d.Status == BookTranslationDraftStatus.Ready
                        || d.Status == BookTranslationDraftStatus.Failed)
            .GroupBy(d => d.Status)
            .Select(g => new { Status = g.Key, Count = g.Count() })
            .ToListAsync(ct);

        var applied = await Drafts.CountAsync(
            d => d.Status == BookTranslationDraftStatus.Applied && d.ClosedAtUtc >= monthStartUtc, ct);

        int Count(BookTranslationDraftStatus s) => live.FirstOrDefault(x => x.Status == s)?.Count ?? 0;

        return new BookTranslationDraftCounts(
            Count(BookTranslationDraftStatus.Pending), Count(BookTranslationDraftStatus.Ready),
            Count(BookTranslationDraftStatus.Failed), applied);
    }

    public async Task<IReadOnlyList<BookLanguages>> ListBookLanguagesAsync(
        IReadOnlyCollection<int>? bookIds, bool activeOnly, CancellationToken ct = default)
    {
        var books = dbContext.Books.AsNoTracking();
        if (bookIds is not null)
            books = books.Where(b => bookIds.Contains(b.Id));
        if (activeOnly)
            books = books.Where(b => b.IsActive);

        var rows = await books
            .OrderBy(b => b.Id)
            .Select(b => new { b.Id, Languages = b.Translations.Select(t => t.Language).ToList() })
            .ToListAsync(ct);

        return rows.Select(r => new BookLanguages(r.Id, r.Languages)).ToList();
    }

    public async Task<BookTranslationCoverage> GetCoverageAsync(bool activeOnly, CancellationToken ct = default)
    {
        var books = dbContext.Books.AsNoTracking();
        if (activeOnly)
            books = books.Where(b => b.IsActive);

        var total = await books.CountAsync(ct);
        var missingEn = await books.CountAsync(b => !b.Translations.Any(t => t.Language == Language.En), ct);
        var missingTr = await books.CountAsync(b => !b.Translations.Any(t => t.Language == Language.Tr), ct);

        return new BookTranslationCoverage(total, missingEn, missingTr);
    }
}
