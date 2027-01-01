using BookStore.Domain.Common;

namespace BookStore.Domain.Currencies;

/// Prices as one customer sees them: in their currency, at one rate.
/// The ONE place a stored amount becomes a shown amount, so the card, the
/// cart and the order can never disagree.
///
/// Dollars → lira: amount × rate, rounded UP to the whole lira (540.88 → 541).
/// Lira → dollars: amount ÷ rate, rounded UP to the cent.
/// A unit price is converted once; totals are sums of converted prices.
public sealed class PriceView
{
    /// Prices are shown in this currency.
    public string Currency { get; }

    /// Prices are stored in this currency.
    public string BaseCurrency { get; }

    /// TRY per USD, margin included. Null when only the same currency can be shown.
    public decimal? TryPerUsd { get; }

    public decimal Step => CurrencyCodes.Step(Currency);
    public string Symbol => CurrencyCodes.Symbol(Currency);
    public bool IsConverted => Currency != BaseCurrency;

    private PriceView(string currency, string baseCurrency, decimal? tryPerUsd)
    {
        Currency = currency;
        BaseCurrency = baseCurrency;
        TryPerUsd = tryPerUsd;
    }

    /// Shown in the stored currency: nothing is converted.
    public static PriceView Identity(string baseCurrency)
    {
        var code = Normalize(baseCurrency);
        return new PriceView(code, code, null);
    }

    public static PriceView Create(string currency, string baseCurrency, decimal tryPerUsd)
    {
        if (tryPerUsd <= 0)
            throw new ArgumentOutOfRangeException(nameof(tryPerUsd), "The rate must be positive.");

        return new PriceView(Normalize(currency), Normalize(baseCurrency), tryPerUsd);
    }

    // ---------- stored → shown ----------

    public decimal Convert(decimal amount, string fromCurrency)
    {
        var from = Normalize(fromCurrency);
        if (from == Currency)
            return amount;

        var factor = FactorFrom(from);
        return CeilTo(amount * factor, Step);
    }

    public decimal? Convert(decimal? amount, string fromCurrency) =>
        amount is { } a ? Convert(a, fromCurrency) : null;

    public Money Convert(Money money) => Money.From(Convert(money.Amount, money.Currency), Currency);

    public decimal FromBase(decimal amount) => Convert(amount, BaseCurrency);

    public decimal? FromBase(decimal? amount) => amount is { } a ? FromBase(a) : null;

    /// A percentage off a shown total, rounded DOWN to the step, so the
    /// total after the discount is still a whole shown amount.
    public Money PercentOff(Money shownTotal, int percent)
    {
        if (shownTotal.Currency != Currency)
            throw new InvalidOperationException($"Expected an amount in {Currency}, got {shownTotal.Currency}.");
        if (percent is < 0 or > 100)
            throw new ArgumentOutOfRangeException(nameof(percent));

        return Money.From(FloorTo(shownTotal.Amount * percent / 100m, Step), Currency);
    }

    // ---------- shown → stored (filters, budgets) ----------

    /// The smallest stored price whose SHOWN price is at least `shownMin`.
    /// Stored prices are whole cents, so the bound is exact.
    public decimal? MinToBase(decimal? shownMin)
    {
        if (shownMin is not { } min || !IsConverted)
            return shownMin;

        // shown(x) >= min  ⇔  x·k > ceil(min) − step  ⇔  x >= floor(that ÷ k) + 0.01
        var below = CeilTo(min, Step) - Step;
        if (below < 0)
            return null;

        return FloorTo(below / FactorFrom(BaseCurrency), BaseGrid) + BaseGrid;
    }

    /// The largest stored price whose SHOWN price is at most `shownMax`.
    public decimal? MaxToBase(decimal? shownMax)
    {
        if (shownMax is not { } max || !IsConverted)
            return shownMax;

        // shown(x) <= max  ⇔  x·k <= floor(max)  ⇔  x <= floor(floor(max) ÷ k)
        return FloorTo(FloorTo(max, Step) / FactorFrom(BaseCurrency), BaseGrid);
    }

    /// A rough stored amount for a shown amount (e.g. a monthly budget).
    public decimal ToBase(decimal shownAmount) =>
        IsConverted ? Math.Round(shownAmount / FactorFrom(BaseCurrency), 2) : shownAmount;

    // ---------- helpers ----------

    private const decimal BaseGrid = 0.01m;

    /// Multiply an amount in `from` by this to get it in Currency.
    private decimal FactorFrom(string from)
    {
        if (TryPerUsd is not { } rate)
            throw new InvalidOperationException($"No exchange rate: can't show {from} amounts in {Currency}.");

        return (from, Currency) switch
        {
            (CurrencyCodes.Usd, CurrencyCodes.Try) => rate,
            (CurrencyCodes.Try, CurrencyCodes.Usd) => 1m / rate,
            _ => throw new InvalidOperationException($"Can't convert {from} to {Currency}.")
        };
    }

    private static decimal CeilTo(decimal value, decimal step) => Math.Ceiling(Math.Round(value / step, 8)) * step;

    private static decimal FloorTo(decimal value, decimal step) => Math.Floor(Math.Round(value / step, 8)) * step;

    private static string Normalize(string code) =>
        CurrencyCodes.TryNormalize(code, out var normalized)
            ? normalized
            : throw new ArgumentException($"Unsupported currency '{code}'.", nameof(code));
}
