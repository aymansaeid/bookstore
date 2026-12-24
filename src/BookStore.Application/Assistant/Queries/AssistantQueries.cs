using BookStore.Application.Abstractions.Messaging;
using BookStore.Application.Books;
using BookStore.Application.Common;
using BookStore.Domain.Assistant;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Assistant.Queries;

// ---------- Status: should the frontend show «اسأل أفندي»? ----------

public sealed record AssistantStatusDto(bool Available, string? Reason);

public sealed record GetAssistantStatusQuery : IQuery<AssistantStatusDto>;

public sealed class GetAssistantStatusQueryHandler(
    IAiChatProvider provider, IAssistantUsageQueries usage, IOptions<AssistantOptions> options)
    : IQueryHandler<GetAssistantStatusQuery, AssistantStatusDto>
{
    public async Task<Result<AssistantStatusDto>> Handle(GetAssistantStatusQuery query, CancellationToken ct)
    {
        if (!provider.IsEnabled)
            return Result.Success(new AssistantStatusDto(false, "Disabled"));

        var spent = await usage.GetCostSinceAsync(AssistantClock.MonthStartUtc(DateTimeOffset.UtcNow), ct);
        return Result.Success(spent >= options.Value.MonthlyBudgetUsd
            ? new AssistantStatusDto(false, "BudgetExhausted")
            : new AssistantStatusDto(true, null));
    }
}

// ---------- One conversation, to restore the chat after a reload ----------

public sealed record AssistantMessageDto(string Role, string Text, IReadOnlyList<BookSummaryDto> Books, DateTimeOffset CreatedAtUtc);

public sealed record AssistantConversationDto(
    Guid ConversationId, string Language, int RemainingMessages, IReadOnlyList<AssistantMessageDto> Messages);

public sealed record GetAssistantConversationQuery(Guid ConversationId, int? CustomerId) : IQuery<AssistantConversationDto>;

public sealed class GetAssistantConversationQueryHandler(IAiConversationRepository conversations, AssistantBookCards cards)
    : IQueryHandler<GetAssistantConversationQuery, AssistantConversationDto>
{
    public async Task<Result<AssistantConversationDto>> Handle(GetAssistantConversationQuery query, CancellationToken ct)
    {
        var conversation = await conversations.GetByPublicIdAsync(query.ConversationId, ct);
        if (conversation is null || !conversation.IsAccessibleBy(query.CustomerId))
            return Result.Failure<AssistantConversationDto>(AssistantErrors.ConversationNotFound);

        var messages = conversation.OrderedMessages;
        var allCards = (await cards.BuildAsync(messages.SelectMany(m => m.GetBookIds()).Distinct().ToList(), ct))
            .ToDictionary(c => c.Id);

        return Result.Success(new AssistantConversationDto(
            conversation.PublicId,
            conversation.Language,
            conversation.RemainingMessages,
            messages.Select(m => new AssistantMessageDto(
                m.Role == AiMessageRole.User ? "user" : "assistant",
                m.Text,
                m.GetBookIds().Where(allCards.ContainsKey).Select(id => allCards[id]).ToList(),
                m.CreatedAtUtc)).ToList()));
    }
}

// ---------- Admin: spend this month ----------

public sealed record AssistantUsageDto(
    string Month, decimal SpentUsd, decimal BudgetUsd, decimal RemainingUsd,
    int Conversations, int Questions, decimal AverageCostPerQuestionUsd,
    long InputTokens, long OutputTokens, long CacheReadTokens, long CacheWriteTokens);

public sealed record GetAssistantUsageQuery(int? Year, int? Month) : IQuery<AssistantUsageDto>;

public sealed class GetAssistantUsageQueryHandler(IAssistantUsageQueries usage, IOptions<AssistantOptions> options)
    : IQueryHandler<GetAssistantUsageQuery, AssistantUsageDto>
{
    public async Task<Result<AssistantUsageDto>> Handle(GetAssistantUsageQuery query, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var year = query.Year is >= 2026 and <= 2100 ? query.Year.Value : now.Year;
        var month = query.Month is >= 1 and <= 12 ? query.Month.Value : now.Month;

        var from = new DateTimeOffset(year, month, 1, 0, 0, 0, TimeSpan.Zero);
        var t = await usage.GetTotalsAsync(from, from.AddMonths(1), ct);
        var budget = options.Value.MonthlyBudgetUsd;

        return Result.Success(new AssistantUsageDto(
            $"{year:D4}-{month:D2}", t.CostUsd, budget, Math.Max(0, budget - t.CostUsd),
            t.Conversations, t.UserMessages,
            t.UserMessages == 0 ? 0 : Math.Round(t.CostUsd / t.UserMessages, 6),
            t.InputTokens, t.OutputTokens, t.CacheReadTokens, t.CacheWriteTokens));
    }
}