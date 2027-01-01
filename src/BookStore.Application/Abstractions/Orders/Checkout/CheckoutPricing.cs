using BookStore.Application.Common;
using BookStore.Domain.Common;
using BookStore.Domain.Coupons;
using BookStore.Domain.Currencies;
using BookStore.Domain.Shipping;

namespace BookStore.Application.Orders.Checkout;

public sealed record ShippingChoice(
    string Code, string? Name, string? Carrier, Money Price, bool IsFree,
    int? MinDays, int? MaxDays, bool IsPickup, bool IsRecommended)
{
    /// What gets snapshotted on the order and shown in emails.
    public string DisplayName => Name ?? Carrier ?? "Standard";
}

public sealed record FreeShippingProgress(decimal Threshold, decimal Remaining, bool Qualified);

/// The ONE place shipping and discount prices are decided. Used by both the
/// quote (cart page) and checkout (what is charged), so they can't drift.
/// Every amount is in the customer's currency: `prices` converts the stored
/// dollar amounts the same way the catalog does.
public static class CheckoutPricing
{
    public const string StandardCode = "standard";
    public const string PickupCode = "pickup";

    /// Rounded down to the currency's step (whole lira, cents), so the total
    /// after the coupon is still a whole shown amount.
    public static Money Discount(Coupon? coupon, Money subtotal, PriceView prices) =>
        coupon is null ? Money.Zero(subtotal.Currency) : prices.PercentOff(subtotal, coupon.DiscountPercentage);

    /// merchandiseTotal = books after coupon, before shipping. That's what the
    /// free-shipping threshold is measured against. Names in `language`.
    public static IReadOnlyList<ShippingChoice> ShippingOptions(
        ShippingZone? zone, Money merchandiseTotal, PickupSettings pickup, string? countryCode,
        PriceView prices, Language language = Language.Ar)
    {
        var currency = merchandiseTotal.Currency;
        var options = new List<ShippingChoice>();

        if (zone is not null)
        {
            var zoneCurrency = zone.FlatRate.Currency;
            var threshold = prices.Convert(zone.FreeShippingThreshold, zoneCurrency);
            var qualifies = threshold is { } t && merchandiseTotal.Amount >= t;
            var standardPrice = qualifies ? Money.Zero(currency) : prices.Convert(zone.FlatRate);

            options.Add(new ShippingChoice(
                StandardCode, null, zone.StandardCarrier, standardPrice, standardPrice.Amount == 0,
                zone.StandardMinDays, zone.StandardMaxDays, IsPickup: false, IsRecommended: true));

            // Extras are never free, whatever the threshold.
            options.AddRange(zone.Options
                .OrderBy(o => o.DisplayOrder)
                .Select(o => new ShippingChoice(
                    o.Code, zone.OptionNameIn(o, language), o.Carrier,
                    Money.From(prices.Convert(o.Price, zoneCurrency), currency), o.Price == 0,
                    o.MinDays, o.MaxDays, IsPickup: false, IsRecommended: false)));
        }

        if (pickup.Enabled
            && countryCode is not null
            && string.Equals(countryCode, pickup.CountryCode, StringComparison.OrdinalIgnoreCase))
        {
            options.Add(new ShippingChoice(
                PickupCode, pickup.NameIn(language), null, Money.Zero(currency), IsFree: true,
                pickup.ReadyInDays, pickup.ReadyInDays, IsPickup: true, IsRecommended: false));
        }

        return options;
    }

    public static FreeShippingProgress? Progress(ShippingZone? zone, Money merchandiseTotal, PriceView prices) =>
        zone is not null && prices.Convert(zone.FreeShippingThreshold, zone.FlatRate.Currency) is { } threshold
            ? new FreeShippingProgress(
                threshold,
                Math.Max(0m, threshold - merchandiseTotal.Amount),
                merchandiseTotal.Amount >= threshold)
            : null;

    /// The gift-wrap fee (kept in the base currency) in the customer's currency.
    public static Money GiftWrapFee(GiftWrapSettings giftWrap, PriceView prices) =>
        Money.From(prices.FromBase(giftWrap.Fee), prices.Currency);
}
