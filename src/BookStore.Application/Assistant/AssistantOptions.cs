namespace BookStore.Application.Assistant;

public enum AiProviderKind
{
    Disabled = 0,
    Claude = 1
}

public sealed class AssistantOptions
{
    public const string SectionName = "Assistant";

    public AiProviderKind Provider { get; init; } = AiProviderKind.Claude;

    /// Hard ceiling, counted by us from real token usage. Reached → «أفندي»
    /// apologises and no API call is made until next month (UTC).
    public decimal MonthlyBudgetUsd { get; init; } = 5m;

    /// Thinking tokens count toward this on Haiku 5.5, so keep it generous.
    public int MaxOutputTokens { get; init; } = 1500;
    public int MaxToolRounds { get; init; } = 4;

    /// Earlier question/answer pairs sent with each new question.
    public int HistoryTurns { get; init; } = 8;

    public int DailyMessagesPerIp { get; init; } = 40;
    public int DailyMessagesPerCustomer { get; init; } = 80;

    /// Mixed into the IP hash so stored hashes can't be reversed by brute force.
    public string IpHashSalt { get; init; } = "change-me";

    public ClaudeSettings Claude { get; init; } = new();
    public AiPricing Pricing { get; init; } = new();
}

public sealed class ClaudeSettings
{
    public string BaseUrl { get; init; } = "https://api.anthropic.com/";
    public string ApiKey { get; init; } = string.Empty;
    public string Model { get; init; } = "claude-haiku-5-5";
    public string ApiVersion { get; init; } = "2023-06-01";
    public int TimeoutSeconds { get; init; } = 60;
}

/// USD per million tokens. Defaults: Claude Haiku 5.5 list prices.
public sealed class AiPricing
{
    public decimal InputPerMTok { get; init; } = 0.10m;
    public decimal OutputPerMTok { get; init; } = 0.50m;
    public decimal CacheReadPerMTok { get; init; } = 0.01m;
    public decimal CacheWritePerMTok { get; init; } = 0.125m;

    /// Requests whose prompt is longer than this are billed at a higher tier.
    public int LongPromptThresholdTokens { get; init; } = 100_000;
    public decimal LongPromptMultiplier { get; init; } = 5m;
}