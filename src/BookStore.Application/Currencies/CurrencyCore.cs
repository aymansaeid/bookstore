using BookStore.Application.Common;
using BookStore.Domain.Common;
using BookStore.Domain.Currencies;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace BookStore.Application.Currencies;

// ---------- Options ----------

public sealed class CurrencyOptions
{
    public const string SectionName = "Currency";

    /// What a visitor sees before choosing (header X-Currency wins).
    public Dictionary<string, string> DefaultByLanguage { get; init; } = new()
    {
        ["ar"] = CurrencyCodes.Try,
        ["tr"] = CurrencyCodes.Try,
        ["en"] = CurrencyCodes.Usd
    };

    public bool RefreshEnabled { get; init; } = true;

    /// How often the bank is asked. It publishes once per business day (~15:30).
    public int RefreshMinutes { get; init; } = 60;

    public string TcmbUrl { get; init; } = "https://www.tcmb.gov.tr/kurlar/today.xml";

    /// A published rate further than this from the last one is refused as a
    /// probable error; the admin can pin a rate by hand.
    public decimal MaxChangePercent { get; init; } = 10m;

    /// Bulletins older than this are flagged in the admin panel and health check.
    /// Covers weekends; long holidays will show the warning.
    public int StaleAfterDays { get; init; } = 4;

    public string DefaultFor(Language language) =>
        DefaultByLanguage.TryGetValue(language.Code(), out var code) && CurrencyCodes.TryNormalize(code, out var normalized)
            ? normalized
            : CurrencyCodes.Try;
}

// ---------- Errors ----------

public static class CurrencyErrors
{
    public static Error Unsupported(string? code) =>
        Error.Validation("Currency.Unsupported", $"Currency '{code}' isn't supported. Use USD or TRY.");

    public static Error RateUnavailable =>
        Error.Conflict("Currency.RateUnavailable", "There is no exchange rate yet. Refresh it or pin one by hand.");

    public static Error SourceUnavailable(string reason) =>
        Error.Failure("Currency.SourceUnavailable", $"The central bank rate couldn't be read: {reason}");

    public static Error RateRejected(decimal rate, decimal previous, decimal changePercent) =>
        Error.Conflict("Currency.RateRejected",
            $"The bank published {rate}, {changePercent:0.#}% away from {previous}. Not used; pin a rate by hand if it's right.");

    public static Error InvalidMargin(string message) => Error.Validation("Currency.InvalidMargin", message);

    public static Error InvalidRate(string message) => Error.Validation("Currency.InvalidRate", message);
}

// ---------- Abstractions ----------

/// The currency the current request shows prices in.
public interface ICurrencyContext
{
    string Current { get; }
}

public sealed record FetchedRate(decimal TryPerUsd, DateOnly PublishedOn);

public sealed class ExchangeRateSourceException(string message, Exception? inner = null) : Exception(message, inner);

/// The central bank's published rate.
public interface IExchangeRateSource
{
    /// Throws ExchangeRateSourceException when the rate can't be read.
    Task<FetchedRate> FetchUsdTryAsync(CancellationToken ct);
}

public interface IExchangeRateRepository
{
    /// Tracked. Created with the default margin if the row is missing.
    Task<ExchangeRatePolicy> GetPolicyAsync(CancellationToken ct = default);

    Task<ExchangeRate?> GetLatestAsync(CancellationToken ct = default);

    Task<bool> ExistsAsync(ExchangeRateSource source, DateOnly publishedOn, CancellationToken ct = default);

    Task<IReadOnlyList<ExchangeRate>> ListRecentAsync(int take, CancellationToken ct = default);

    void Add(ExchangeRate rate);
}

// ---------- Current rate (cached) ----------

public sealed record ExchangeRateSnapshot(
    decimal? MarketRate, DateOnly? PublishedOn, DateTimeOffset? RetrievedAtUtc,
    decimal MarginPercent, decimal? ManualRate, decimal? EffectiveRate)
{
    public bool IsPinned => ManualRate is not null;
}

public interface IExchangeRates
{
    Task<ExchangeRateSnapshot> GetCurrentAsync(CancellationToken ct = default);

    /// After the rate, margin or pin changes.
    void Invalidate();
}

public sealed class ExchangeRates(IExchangeRateRepository repository, IMemoryCache cache) : IExchangeRates
{
    private const string CacheKey = "currency:snapshot";
    private static readonly TimeSpan CacheFor = TimeSpan.FromMinutes(5);

    public async Task<ExchangeRateSnapshot> GetCurrentAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out ExchangeRateSnapshot? cached) && cached is not null)
            return cached;

        var policy = await repository.GetPolicyAsync(ct);
        var latest = await repository.GetLatestAsync(ct);

        var snapshot = new ExchangeRateSnapshot(
            latest?.Rate, latest?.PublishedOn, latest?.RetrievedAtUtc,
            policy.MarginPercent, policy.ManualRate, policy.EffectiveRate(latest?.Rate));

        cache.Set(CacheKey, snapshot, CacheFor);
        return snapshot;
    }

    public void Invalidate() => cache.Remove(CacheKey);
}

// ---------- Price views ----------

public interface IPriceViews
{
    /// Prices stored as they are (admin screens, base-currency reports).
    PriceView Base { get; }

    /// The request's currency. Falls back to Base while there is no rate:
    /// every DTO carries its Currency, so the client shows what it got.
    Task<PriceView> ForRequestAsync(CancellationToken ct = default);

    /// A given currency, or null when there is no rate to get there.
    Task<PriceView?> ForAsync(string currency, CancellationToken ct = default);

    /// For money that will be charged (quote, checkout): the currency the
    /// client asked for, else the request's. Never falls back silently:
    /// an unknown code or a missing rate is an error.
    Task<Result<PriceView>> ForPaymentAsync(string? requested, CancellationToken ct = default);
}

public sealed class PriceViews(
    ICurrencyContext currencyContext, IExchangeRates rates, IOptions<StoreOptions> storeOptions) : IPriceViews
{
    private PriceView? _forRequest;

    public PriceView Base => PriceView.Identity(storeOptions.Value.Currency);

    public async Task<PriceView> ForRequestAsync(CancellationToken ct = default) =>
        _forRequest ??= await ForAsync(currencyContext.Current, ct) ?? Base;

    public async Task<Result<PriceView>> ForPaymentAsync(string? requested, CancellationToken ct = default)
    {
        var code = string.IsNullOrWhiteSpace(requested) ? currencyContext.Current : requested;
        if (!CurrencyCodes.TryNormalize(code, out var normalized))
            return Result.Failure<PriceView>(CurrencyErrors.Unsupported(code));

        var view = await ForAsync(normalized, ct);
        return view is null
            ? Result.Failure<PriceView>(CurrencyErrors.RateUnavailable)
            : Result.Success(view);
    }

    public async Task<PriceView?> ForAsync(string currency, CancellationToken ct = default)
    {
        if (!CurrencyCodes.TryNormalize(currency, out var code))
            return null;

        var baseView = Base;
        if (code == baseView.Currency)
            return baseView;

        var snapshot = await rates.GetCurrentAsync(ct);
        return snapshot.EffectiveRate is { } rate
            ? PriceView.Create(code, baseView.Currency, rate)
            : null;
    }
}
