using BookStore.Domain.Currencies;
using BookStore.Domain.Orders;

namespace BookStore.Application.Payments;

public sealed record PaymentMethodAvailability(PaymentMethod Method, bool Available, string? UnavailableReason);

/// One answer to "can this order be paid this way?", shared by the methods
/// list the checkout page shows and by checkout itself.
public static class PaymentMethodPolicy
{
    public const string Disabled = "Disabled";
    public const string CountryRequired = "CountryRequired";
    public const string CountryNotSupported = "CountryNotSupported";
    public const string OrderTotalTooHigh = "OrderTotalTooHigh";
    public const string CurrencyNotSupported = "CurrencyNotSupported";

    public static readonly PaymentMethod[] DisplayOrder =
        [PaymentMethod.BankTransfer, PaymentMethod.CashOnDelivery, PaymentMethod.Card];

    public static bool IsEnabled(PaymentMethod method, PaymentMethodOptions o) => method switch
    {
        PaymentMethod.Card => o.CardEnabled,
        PaymentMethod.BankTransfer => o.BankTransferEnabled,
        PaymentMethod.CashOnDelivery => o.CashOnDeliveryEnabled,
        _ => false
    };

    /// currency: the order's. Bank transfer needs an account in it; cash on
    /// delivery is lira only (the courier collects lira).
    public static PaymentMethodAvailability Check(
        PaymentMethod method, string? countryCode, decimal? orderTotal, string currency, PaymentMethodOptions o)
    {
        if (!IsEnabled(method, o))
            return new(method, false, Disabled);

        if (method == PaymentMethod.BankTransfer)
            return o.AccountFor(currency) is null
                ? new(method, false, CurrencyNotSupported)
                : new(method, true, null);

        if (method != PaymentMethod.CashOnDelivery)
            return new(method, true, null);

        if (!string.Equals(currency, CurrencyCodes.Try, StringComparison.OrdinalIgnoreCase))
            return new(method, false, CurrencyNotSupported);

        if (string.IsNullOrWhiteSpace(countryCode))
            return new(method, false, CountryRequired);

        if (!o.CashOnDeliveryCountries.Contains(countryCode.Trim(), StringComparer.OrdinalIgnoreCase))
            return new(method, false, CountryNotSupported);

        if (o.CashOnDeliveryMaxTotal > 0 && orderTotal > o.CashOnDeliveryMaxTotal)
            return new(method, false, OrderTotalTooHigh);

        return new(method, true, null);
    }
}