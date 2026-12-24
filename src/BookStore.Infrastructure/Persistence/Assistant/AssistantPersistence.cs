using BookStore.Application.Assistant;
using BookStore.Domain.Assistant;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace BookStore.Infrastructure.Persistence.Assistant;

public sealed class AiConversationConfiguration : IEntityTypeConfiguration<AiConversation>
{
    public void Configure(EntityTypeBuilder<AiConversation> builder)
    {
        builder.ToTable("AiConversations");
        builder.HasKey(c => c.Id);
        builder.HasIndex(c => c.PublicId).IsUnique();
        builder.HasIndex(c => c.CustomerId);
        builder.HasIndex(c => c.StartedAtUtc);
        builder.Property(c => c.Language).HasMaxLength(2).IsRequired();

        builder.HasMany(c => c.Messages).WithOne().HasForeignKey("ConversationId").OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(c => c.Messages).UsePropertyAccessMode(PropertyAccessMode.Field);

        builder.Ignore(c => c.IsFull);
        builder.Ignore(c => c.RemainingMessages);
        builder.Ignore(c => c.OrderedMessages);
    }
}

public sealed class AiMessageConfiguration : IEntityTypeConfiguration<AiMessage>
{
    public void Configure(EntityTypeBuilder<AiMessage> builder)
    {
        builder.ToTable("AiMessages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Role).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(m => m.Text).IsRequired();
        builder.Property(m => m.BookIds).HasMaxLength(200);
        builder.Property(m => m.SenderIpHash).HasMaxLength(64);
        builder.Property(m => m.CostUsd).HasPrecision(18, 6);

        builder.HasIndex(m => m.CreatedAtUtc);
        builder.HasIndex(m => new { m.SenderIpHash, m.CreatedAtUtc });
        builder.HasIndex(m => new { m.CustomerId, m.CreatedAtUtc });
    }
}

public sealed class AiConversationRepository(BookStoreDbContext dbContext) : IAiConversationRepository
{
    public Task<AiConversation?> GetByPublicIdAsync(Guid publicId, CancellationToken ct = default) =>
        dbContext.AiConversations.Include(c => c.Messages).FirstOrDefaultAsync(c => c.PublicId == publicId, ct);

    public void Add(AiConversation conversation) => dbContext.AiConversations.Add(conversation);
}

public sealed class AssistantUsageQueries(BookStoreDbContext dbContext) : IAssistantUsageQueries
{
    private IQueryable<AiMessage> Messages => dbContext.Set<AiMessage>().AsNoTracking();

    public async Task<decimal> GetCostSinceAsync(DateTimeOffset fromUtc, CancellationToken ct = default) =>
        await Messages.Where(m => m.CreatedAtUtc >= fromUtc).SumAsync(m => (decimal?)m.CostUsd, ct) ?? 0m;

    public Task<int> CountUserMessagesByIpSinceAsync(string ipHash, DateTimeOffset sinceUtc, CancellationToken ct = default) =>
        Messages.CountAsync(m => m.Role == AiMessageRole.User && m.SenderIpHash == ipHash && m.CreatedAtUtc >= sinceUtc, ct);

    public Task<int> CountUserMessagesByCustomerSinceAsync(int customerId, DateTimeOffset sinceUtc, CancellationToken ct = default) =>
        Messages.CountAsync(m => m.Role == AiMessageRole.User && m.CustomerId == customerId && m.CreatedAtUtc >= sinceUtc, ct);

    public async Task<AssistantUsageTotals> GetTotalsAsync(
        DateTimeOffset fromUtc, DateTimeOffset toUtcExclusive, CancellationToken ct = default)
    {
        var inRange = Messages.Where(m => m.CreatedAtUtc >= fromUtc && m.CreatedAtUtc < toUtcExclusive);

        var sums = await inRange
            .GroupBy(_ => 1)
            .Select(g => new
            {
                Questions = g.Count(m => m.Role == AiMessageRole.User),
                Input = g.Sum(m => (long)m.InputTokens),
                Output = g.Sum(m => (long)m.OutputTokens),
                CacheRead = g.Sum(m => (long)m.CacheReadTokens),
                CacheWrite = g.Sum(m => (long)m.CacheWriteTokens),
                Cost = g.Sum(m => m.CostUsd)
            })
            .FirstOrDefaultAsync(ct);

        var conversations = await dbContext.AiConversations.AsNoTracking()
            .CountAsync(c => c.StartedAtUtc >= fromUtc && c.StartedAtUtc < toUtcExclusive, ct);

        return sums is null
            ? new AssistantUsageTotals(conversations, 0, 0, 0, 0, 0, 0m)
            : new AssistantUsageTotals(conversations, sums.Questions, sums.Input, sums.Output, sums.CacheRead, sums.CacheWrite, sums.Cost);
    }
}