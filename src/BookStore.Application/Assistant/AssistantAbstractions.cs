using BookStore.Application.Common;
using BookStore.Domain.Assistant;

namespace BookStore.Application.Assistant;

public interface IAiConversationRepository
{
    Task<AiConversation?> GetByPublicIdAsync(Guid publicId, CancellationToken ct = default);
    void Add(AiConversation conversation);
}

public sealed record AssistantUsageTotals(
    int Conversations, int UserMessages,
    long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens,
    decimal CostUsd);

public interface IAssistantUsageQueries
{
    Task<decimal> GetCostSinceAsync(DateTimeOffset fromUtc, CancellationToken ct = default);
    Task<int> CountUserMessagesByIpSinceAsync(string ipHash, DateTimeOffset sinceUtc, CancellationToken ct = default);
    Task<int> CountUserMessagesByCustomerSinceAsync(int customerId, DateTimeOffset sinceUtc, CancellationToken ct = default);
    Task<AssistantUsageTotals> GetTotalsAsync(DateTimeOffset fromUtc, DateTimeOffset toUtcExclusive, CancellationToken ct = default);
}

public static class AssistantErrors
{
    public static Error ConversationNotFound =>
        Error.NotFound("Assistant.ConversationNotFound", "That conversation was not found.");
}

public static class AssistantClock
{
    public static DateTimeOffset MonthStartUtc(DateTimeOffset nowUtc) =>
        new(nowUtc.Year, nowUtc.Month, 1, 0, 0, 0, TimeSpan.Zero);
}