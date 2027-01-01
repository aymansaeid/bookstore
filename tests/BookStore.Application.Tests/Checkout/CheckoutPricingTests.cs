using BookStore.Application.Common;
using BookStore.Application.Orders.Checkout;
using BookStore.Domain.Common;
using BookStore.Domain.Currencies;
using BookStore.Domain.Shipping;
using FluentAssertions;

namespace BookStore.Application.Tests.Checkout;

public class CheckoutPricingTests
{
    private static readonly PickupSettings Pickup = new()
    {
        Enabled = true,
        AddressLine1 = "Shop",
        PostalCode = "34000",
        CountryCode = "TR",
        ReadyInDays = 1
    };

    private static ShippingZone TurkeyZone()
    {
        var zone = ShippingZone.Create("Turkey", Money.From(60m, "TRY"), ["TR"]);
        zone.SetDeliveryDetails("Yurtiçi Kargo", 2, 4, freeShippingThreshold: 1500m,
            [new ShippingOptionInput("express", "Aras السريع", "Aras Kargo", 90m, 1, 2)]);
        return zone;
    }

    private static Money Try(decimal amount) => Money.From(amount, "TRY");

    private static readonly PriceView Lira = PriceView.Identity("TRY");

    // $1 = 52.734 ₺ (51.70 + 2%)
    private static readonly PriceView LiraFromDollars = PriceView.Create("TRY", "USD", 52.734m);

    private static ShippingZone DollarZone()
    {
        var zone = ShippingZone.Create("Turkey", Money.From(1.50m, "USD"), ["TR"]);
        zone.SetDeliveryDetails("Yurtiçi Kargo", 2, 4, freeShippingThreshold: 30m,
            [new ShippingOptionInput("express", "Aras السريع", "Aras Kargo", 2.25m, 1, 2)]);
        return zone;
    }

    [Fact]
    public void BelowThreshold_StandardCostsTheFlatRate()
    {
        var options = CheckoutPricing.ShippingOptions(TurkeyZone(), Try(1499.99m), Pickup, "TR", Lira);

        options.Single(o => o.Code == "standard").Price.Amount.Should().Be(60m);
    }

    [Fact]
    public void AtThreshold_StandardIsFree_ButExpressIsNot()
    {
        var options = CheckoutPricing.ShippingOptions(TurkeyZone(), Try(1500m), Pickup, "TR", Lira);

        options.Single(o => o.Code == "standard").IsFree.Should().BeTrue();
        options.Single(o => o.Code == "express").Price.Amount.Should().Be(90m);
    }

    [Fact]
    public void Pickup_OnlyForTheShopsCountry()
    {
        CheckoutPricing.ShippingOptions(TurkeyZone(), Try(100m), Pickup, "TR", Lira)
            .Should().Contain(o => o.IsPickup);

        CheckoutPricing.ShippingOptions(null, Try(100m), Pickup, "DE", Lira)
            .Should().BeEmpty();
    }

    [Fact]
    public void Progress_ReportsRemainingAmount()
    {
        var progress = CheckoutPricing.Progress(TurkeyZone(), Try(1200m), Lira)!;

        progress.Remaining.Should().Be(300m);
        progress.Qualified.Should().BeFalse();
    }

    [Fact]
    public void DollarZone_IsChargedInLira_RoundedUp()
    {
        var options = CheckoutPricing.ShippingOptions(DollarZone(), Try(500m), Pickup, "TR", LiraFromDollars);

        options.Single(o => o.Code == "standard").Price.Should().Be(Money.From(80m, "TRY"));   // 79.10 → 80
        options.Single(o => o.Code == "express").Price.Should().Be(Money.From(119m, "TRY"));   // 118.65 → 119
    }

    [Fact]
    public void DollarThreshold_IsComparedInLira()
    {
        // $30 → 1,582.02 → 1,583 ₺
        CheckoutPricing.ShippingOptions(DollarZone(), Try(1582m), Pickup, "TR", LiraFromDollars)
            .Single(o => o.Code == "standard").IsFree.Should().BeFalse();
        CheckoutPricing.ShippingOptions(DollarZone(), Try(1583m), Pickup, "TR", LiraFromDollars)
            .Single(o => o.Code == "standard").IsFree.Should().BeTrue();

        var progress = CheckoutPricing.Progress(DollarZone(), Try(1500m), LiraFromDollars)!;
        progress.Threshold.Should().Be(1583m);
        progress.Remaining.Should().Be(83m);
    }

    [Fact]
    public void CouponDiscount_RoundsDownToTheWholeLira()
    {
        var coupon = BookStore.Domain.Coupons.Coupon.Create("TEN", 15, DateTimeOffset.UtcNow.AddDays(1), null);

        CheckoutPricing.Discount(coupon, Try(1623m), LiraFromDollars).Should().Be(Money.From(243m, "TRY")); // 243.45
        CheckoutPricing.Discount(null, Try(1623m), LiraFromDollars).Amount.Should().Be(0m);
    }
}
