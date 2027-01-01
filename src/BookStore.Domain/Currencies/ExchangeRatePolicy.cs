using BookStore.Domain.Common;

namespace BookStore.Domain.Currencies;

/// How the shop turns the bank's rate into the rate customers see.
/// One row (Id 1). The admin sets a margin, or pins a rate by hand.
public sealed class ExchangeRatePolicy : AggregateRoot<int>
{
    public const int SingletonId = 1;
    public const decimal DefaultMarginPercent = 2m;
    public const decimal MaxMarginPercent = 20m;

    /// Added on top of the bank's rate: covers the bank's spread and the
    /// lira moving during the 48-hour transfer window.
    public decimal MarginPercent { get; private set; }

    /// When set, this rate is used as is (no margin) until cleared.
    public decimal? ManualRate { get; private set; }
    public DateTimeOffset? ManualRateSetAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    private ExchangeRatePolicy() { } // EF Core

    public static ExchangeRatePolicy CreateDefault(DateTimeOffset atUtc) => new()
    {
        Id = SingletonId,
        MarginPercent = DefaultMarginPercent,
        UpdatedAtUtc = atUtc
    };

    public void SetMargin(decimal percent, DateTimeOffset atUtc)
    {
        if (percent < 0 || percent > MaxMarginPercent)
            throw new ArgumentOutOfRangeException(nameof(percent), $"The margin must be between 0 and {MaxMarginPercent}%.");

        MarginPercent = Math.Round(percent, 2);
        UpdatedAtUtc = atUtc;
    }

    public void PinRate(decimal rate, DateTimeOffset atUtc)
    {
        if (rate <= 0 || rate >= ExchangeRate.MaxRate)
            throw new ArgumentOutOfRangeException(nameof(rate), "The rate must be positive and realistic.");

        ManualRate = Math.Round(rate, 4);
        ManualRateSetAtUtc = atUtc;
        UpdatedAtUtc = atUtc;
    }

    public void UnpinRate(DateTimeOffset atUtc)
    {
        ManualRate = null;
        ManualRateSetAtUtc = null;
        UpdatedAtUtc = atUtc;
    }

    /// TRY per USD that customers see, or null when there is nothing to go on.
    public decimal? EffectiveRate(decimal? marketRate) =>
        ManualRate ?? (marketRate is { } m ? Math.Round(m * (1 + MarginPercent / 100m), 4) : null);
}
