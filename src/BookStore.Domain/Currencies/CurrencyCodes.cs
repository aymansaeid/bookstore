namespace BookStore.Domain.Currencies;

/// The currencies a customer can pay in. Prices are kept in one base
/// currency (Store:Currency, USD) and shown in either.
public static class CurrencyCodes
{
    public const string Usd = "USD";
    public const string Try = "TRY";

    public static readonly IReadOnlyList<string> All = [Usd, Try];

    public static bool TryNormalize(string? code, out string normalized)
    {
        normalized = (code ?? string.Empty).Trim().ToUpperInvariant();
        return All.Contains(normalized);
    }

    public static string Symbol(string code) => code switch
    {
        Usd => "$",
        Try => "₺",
        _ => code
    };

    /// The smallest amount shown: whole lira, cents for dollars.
    public static decimal Step(string code) => code == Try ? 1m : 0.01m;
}
