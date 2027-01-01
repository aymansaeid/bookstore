using BookStore.Domain.Common;

namespace BookStore.Domain.Currencies;

public enum ExchangeRateSource
{
    /// Türkiye Cumhuriyet Merkez Bankası, USD ForexSelling.
    Tcmb = 0
}

/// One published market rate: how many lira one dollar costs.
/// History: one row per source and publication day.
public sealed class ExchangeRate : Entity<int>
{
    public const decimal MaxRate = 1_000_000m;

    public string BaseCurrency { get; private set; } = CurrencyCodes.Usd;
    public string QuoteCurrency { get; private set; } = CurrencyCodes.Try;

    /// Quote per 1 base (TRY per USD), as published, no margin.
    public decimal Rate { get; private set; }

    public ExchangeRateSource Source { get; private set; }

    /// The bulletin date the bank put on the rate.
    public DateOnly PublishedOn { get; private set; }

    public DateTimeOffset RetrievedAtUtc { get; private set; }

    private ExchangeRate() { } // EF Core

    public static ExchangeRate Record(
        decimal rate, ExchangeRateSource source, DateOnly publishedOn, DateTimeOffset retrievedAtUtc)
    {
        if (rate <= 0 || rate >= MaxRate)
            throw new ArgumentOutOfRangeException(nameof(rate), "An exchange rate must be positive and realistic.");

        return new ExchangeRate
        {
            BaseCurrency = CurrencyCodes.Usd,
            QuoteCurrency = CurrencyCodes.Try,
            Rate = Math.Round(rate, 6),
            Source = source,
            PublishedOn = publishedOn,
            RetrievedAtUtc = retrievedAtUtc
        };
    }

    /// How far a new rate is from this one, in percent (always positive).
    public decimal ChangePercentTo(decimal newRate) => Math.Abs(newRate - Rate) / Rate * 100m;
}
