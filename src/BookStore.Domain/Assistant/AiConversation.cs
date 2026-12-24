using System.Globalization;
using BookStore.Domain.Common;

namespace BookStore.Domain.Assistant;

public enum AiMessageRole
{
    User = 0,
    Assistant = 1
}

public sealed record AiUsageRecord(
    int InputTokens, int OutputTokens, int CacheReadTokens, int CacheWriteTokens, decimal CostUsd)
{
    public static readonly AiUsageRecord None = new(0, 0, 0, 0, 0m);
}

public sealed class AiMessage : Entity<int>
{
    public AiMessageRole Role { get; private set; }
    public string Text { get; private set; } = string.Empty;

    /// Assistant only: the store books shown under the answer, in order ("12,40,7").
    public string? BookIds { get; private set; }

    /// User only: who asked, for the daily limits. The IP is stored hashed.
    public int? CustomerId { get; private set; }
    public string? SenderIpHash { get; private set; }

    /// Assistant only: what this answer cost, all tool rounds included.
    public int InputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public int CacheReadTokens { get; private set; }
    public int CacheWriteTokens { get; private set; }
    public decimal CostUsd { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; private set; }

    private AiMessage() { } // EF Core

    internal static AiMessage FromUser(string text, int? customerId, string ipHash, DateTimeOffset atUtc) =>
        new()
        {
            Role = AiMessageRole.User,
            Text = text,
            CustomerId = customerId,
            SenderIpHash = ipHash,
            CreatedAtUtc = atUtc
        };

    internal static AiMessage FromAssistant(string text, IReadOnlyList<int> bookIds, AiUsageRecord usage, DateTimeOffset atUtc) =>
        new()
        {
            Role = AiMessageRole.Assistant,
            Text = text,
            BookIds = bookIds.Count == 0 ? null : string.Join(',', bookIds),
            InputTokens = usage.InputTokens,
            OutputTokens = usage.OutputTokens,
            CacheReadTokens = usage.CacheReadTokens,
            CacheWriteTokens = usage.CacheWriteTokens,
            CostUsd = usage.CostUsd,
            CreatedAtUtc = atUtc
        };

    public IReadOnlyList<int> GetBookIds() =>
        string.IsNullOrEmpty(BookIds)
            ? []
            : BookIds.Split(',').Select(s => int.Parse(s, CultureInfo.InvariantCulture)).ToList();
}

/// One chat with «أفندي». Messages are always stored in pairs (question,
/// answer), so the history sent back to the model always alternates.
public sealed class AiConversation : AggregateRoot<int>
{
    public const int MaxUserMessages = 40;
    public const int MaxMessageLength = 1000;

    public Guid PublicId { get; private set; }
    public int? CustomerId { get; private set; }
    public string Language { get; private set; } = "ar";
    public DateTimeOffset StartedAtUtc { get; private set; }
    public DateTimeOffset LastMessageAtUtc { get; private set; }
    public int UserMessageCount { get; private set; }

    private readonly List<AiMessage> _messages = [];
    public IReadOnlyCollection<AiMessage> Messages => _messages.AsReadOnly();

    public IReadOnlyList<AiMessage> OrderedMessages =>
        _messages.OrderBy(m => m.CreatedAtUtc).ThenBy(m => m.Role).ToList();

    public bool IsFull => UserMessageCount >= MaxUserMessages;
    public int RemainingMessages => Math.Max(0, MaxUserMessages - UserMessageCount);

    private AiConversation() { } // EF Core

    public static AiConversation Start(int? customerId, string language, DateTimeOffset nowUtc) =>
        new()
        {
            PublicId = Guid.NewGuid(),
            CustomerId = customerId,
            Language = language is "en" or "tr" ? language : "ar",
            StartedAtUtc = nowUtc,
            LastMessageAtUtc = nowUtc
        };

    /// A guest conversation is reachable by whoever holds its id (a random
    /// GUID). Once it belongs to a customer, only that customer can open it.
    public bool IsAccessibleBy(int? customerId) => CustomerId is null || CustomerId == customerId;

    /// A guest who signs in mid-conversation keeps it.
    public void ClaimFor(int customerId) => CustomerId ??= customerId;

    public void RecordExchange(
        string question, string ipHash, DateTimeOffset askedAtUtc,
        string answer, IReadOnlyList<int> bookIds, AiUsageRecord usage, DateTimeOffset answeredAtUtc)
    {
        if (IsFull)
            throw new InvalidOperationException("This conversation has reached its message limit.");
        if (string.IsNullOrWhiteSpace(question) || question.Trim().Length > MaxMessageLength)
            throw new ArgumentException($"A question is 1 to {MaxMessageLength} characters.", nameof(question));
        if (string.IsNullOrWhiteSpace(answer))
            throw new ArgumentException("An answer is required.", nameof(answer));

        _messages.Add(AiMessage.FromUser(question.Trim(), CustomerId, ipHash, askedAtUtc));
        _messages.Add(AiMessage.FromAssistant(answer.Trim(), bookIds, usage, answeredAtUtc));
        UserMessageCount++;
        LastMessageAtUtc = answeredAtUtc;
    }
}