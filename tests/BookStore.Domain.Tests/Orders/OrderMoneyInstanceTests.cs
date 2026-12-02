using BookStore.Domain.Common;
using BookStore.Domain.Orders;
using FluentAssertions;

namespace BookStore.Domain.Tests.Orders;

/// EF Core fails to save an order whose owned Money values share an instance
/// ("property 'OrderId' belongs to the type 'Order.PathDiscountAmount#Money'
/// but is being used with an instance of type 'Order.DiscountAmount#Money'").
public class OrderMoneyInstanceTests
{
    private static Order NewOrder()
    {
        var address = Address.Create("Buyer", "5550000000", "Line 1", null, "Istanbul", null, "34000", "TR");
        var order = Order.Create("buyer@example.com", address, "TRY", "idem-key-0001", "2026-11", null);
        order.AddLine(1, "زاد المعاد", 2, Money.From(500m, "TRY"));
        return order;
    }

    [Fact]
    public void PathDiscount_IsNotSharedWithDiscountAmount()
    {
        var order = NewOrder();
        var amount = Money.From(100m, "TRY");

        order.ApplyPathDiscount(3, amount);

        order.PathDiscountAmount.Should().NotBeSameAs(order.DiscountAmount);
        order.PathDiscountAmount.Should().NotBeSameAs(amount);
        order.DiscountAmount.Amount.Should().Be(100m);
        order.Total.Amount.Should().Be(900m);
    }

    [Fact]
    public void ValuesFromOtherEntities_AreCopied()
    {
        var order = NewOrder();
        var flatRate = Money.From(90m, "TRY");   // stands in for ShippingZone.FlatRate
        var fee = Money.From(50m, "TRY");

        order.SetShippingMethod("standard", "PTT", flatRate);
        order.AddGiftWrap(fee, null);

        order.ShippingCost.Should().NotBeSameAs(flatRate);
        order.GiftWrapFee.Should().NotBeSameAs(fee);
        order.Total.Amount.Should().Be(1140m);
    }

    [Fact]
    public void LinePrice_IsNotTheBooksInstance()
    {
        var bookPrice = Money.From(2400m, "TRY");   // stands in for Book.Price
        var address = Address.Create("Buyer", "5550000000", "Line 1", null, "Istanbul", null, "34000", "TR");
        var order = Order.Create("buyer@example.com", address, "TRY", "idem-key-0002", "2026-11", null);

        order.AddLine(7, "فتح الباري", 1, bookPrice);

        order.Lines.Single().UnitPriceAtPurchase.Should().NotBeSameAs(bookPrice);
    }
}