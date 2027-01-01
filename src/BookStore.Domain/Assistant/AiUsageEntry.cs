using BookStore.Domain.Common;

namespace BookStore.Domain.Assistant;

/// What an AI feature other than the chat spent. One row per model call,
/// written in the same save as the work it paid for.
public static class AiFeatures
{
    public const string BookTranslation = "BookTranslation";
}

public sealed class AiUsageEntry : Entity<int>
{
    public const int MaxFeatureLength = 40;
    public const int MaxReferenceLength = 100;

    public string Feature { get; private set; } = string.Empty;

    /// What the call was for, e.g. "book:12/en".
    public string Reference { get; private set; } = string.Empty;

    public int InputTokens { get; private set; }
    public int OutputTokens { get; private set; }
    public int CacheReadTokens { get; private set; }
    public int CacheWriteTokens { get; private set; }
    public decimal CostUsd { get; private set; }
    public bool Succeeded { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    private AiUsageEntry() { } // EF Core

    public static AiUsageEntry Record(
        string feature, string reference, AiUsageRecord usage, bool succeeded, DateTimeOffset atUtc)
    {
        if (string.IsNullOrWhiteSpace(feature) || feature.Length > MaxFeatureLength)
            throw new ArgumentException($"Feature is required, at most {MaxFeatureLength} characters.", nameof(feature));

        var trimmedReference = (reference ?? string.Empty).Trim();
        if (trimmedReference.Length > MaxReferenceLength)
            trimmedReference = trimmedReference[..MaxReferenceLength];

        return new AiUsageEntry
        {
            Feature = feature,
            Reference = trimmedReference,
            InputTokens = usage.InputTokens,
            OutputTokens = usage.OutputTokens,
            CacheReadTokens = usage.CacheReadTokens,
            CacheWriteTokens = usage.CacheWriteTokens,
            CostUsd = usage.CostUsd,
            Succeeded = succeeded,
            CreatedAtUtc = atUtc
        };
    }
}
