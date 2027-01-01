using BookStore.Application.Payments;
using BookStore.Domain.Common;
using BookStore.Domain.Currencies;
using BookStore.Domain.Orders;
using FluentAssertions;

namespace BookStore.Domain.Tests.Currencies;

public class OrderCurrencyTests
{
    private static Order NewOrder(string currency)
    {
        var address = Address.Create("Buyer", "5550000000", "Line 1", null, "Istanbul", null, "34000", "TR");
        return Order.Create("buyer@example.com", address, currency, $"idem-{Guid.NewGuid():N}", "2027-01", null);
    }

    [Fact]
    public void LiraOrder_CountsInDollars_AtItsOwnRate()
    {
        var order = NewOrder("TRY");
        order.AddLine(1, "Book", 2, Money.From(541m, "TRY"));     // 1,082
        order.ApplyDiscount("TEN", Money.From(108m, "TRY"));      // −108
        order.SetExchangeRate(52.734m);

        order.ExchangeRate.Should().Be(52.734m);
        order.MerchandisePaid.Should().Be(974m);
        order.InBaseCurrency(order.MerchandisePaid).Should().Be(18.47m); // 18.4700…
    }

    [Fact]
    public void DollarOrder_HasNoRate_AndCountsAsIs()
    {
        var order = NewOrder("USD");
        order.AddLine(1, "Book", 1, Money.From(10.25m, "USD"));

        order.ExchangeRate.Should().BeNull();
        order.InBaseCurrency(order.Total.Amount).Should().Be(10.25m);
        order.Invoking(o => o.SetExchangeRate(52m)).Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void ARate_MustBePositive()
    {
        NewOrder("TRY").Invoking(o => o.SetExchangeRate(0m)).Should().Throw<ArgumentOutOfRangeException>();
    }

    [Theory]
    [InlineData(1541, "TRY", "1,541 ₺")]
    [InlineData(540.5, "TRY", "540.50 ₺")]
    [InlineData(1234.5, "USD", "$1,234.50")]
    [InlineData(-4.1, "USD", "-$4.10")]
    [InlineData(25, "EUR", "25.00 EUR")]
    public void Format_IsTheSameOnEveryServer(decimal amount, string currency, string expected)
    {
        CurrencyCodes.Format(amount, currency).Should().Be(expected);
    }
}

public class PaymentMethodCurrencyTests
{
    private static readonly PaymentMethodOptions Options = new()
    {
        BankTransferEnabled = true,
        CashOnDeliveryEnabled = true,
        CashOnDeliveryCountries = ["TR"],
        BankAccounts = new(StringComparer.OrdinalIgnoreCase)
        {
            ["TRY"] = new() { AccountHolder = "AYMAN SAEID", BankName = "YAPI KREDI", Iban = "TR31 0006 7010 0000 0028 6271 50" },
            ["USD"] = new() { AccountHolder = "AYMAN SAEID", BankName = "YAPI KREDI", Iban = "TR78 0006 7010 0000 0010 9510 61" }
        }
    };

    [Fact]
    public void EachCurrency_GetsItsOwnIban()
    {
        Options.AccountFor("TRY")!.Iban.Should().StartWith("TR31");
        Options.AccountFor("usd")!.Iban.Should().StartWith("TR78");
    }

    [Fact]
    public void Transfer_NeedsAnAccountInTheOrdersCurrency()
    {
        var liraOnly = new PaymentMethodOptions
        {
            BankTransferEnabled = true,
            BankAccounts = new() { ["TRY"] = new() { Iban = "TR31 0006 7010 0000 0028 6271 50" } }
        };

        PaymentMethodPolicy.Check(PaymentMethod.BankTransfer, "TR", 100m, "TRY", liraOnly).Available.Should().BeTrue();
        PaymentMethodPolicy.Check(PaymentMethod.BankTransfer, "TR", 10m, "USD", liraOnly)
            .UnavailableReason.Should().Be(PaymentMethodPolicy.CurrencyNotSupported);
    }

    [Fact]
    public void CashOnDelivery_IsLiraOnly()
    {
        PaymentMethodPolicy.Check(PaymentMethod.CashOnDelivery, "TR", 500m, "TRY", Options).Available.Should().BeTrue();
        PaymentMethodPolicy.Check(PaymentMethod.CashOnDelivery, "TR", 10m, "USD", Options)
            .UnavailableReason.Should().Be(PaymentMethodPolicy.CurrencyNotSupported);
    }

    [Fact]
    public void Instructions_ShowTheIbanOfTheOrdersCurrency()
    {
        var address = Address.Create("Buyer", "5550000000", "Line 1", null, "Istanbul", null, "34000", "TR");
        var order = Order.Create("buyer@example.com", address, "USD", "idem-usd-0001", "2027-01", null);
        order.AddLine(1, "Book", 1, Money.From(10.25m, "USD"));
        order.PlaceWithManualPayment(PaymentMethod.BankTransfer, OrderChannel.Website, DateTimeOffset.UtcNow.AddHours(48));

        var instructions = ManualPayments.Instructions(order, Options);

        instructions.Currency.Should().Be("USD");
        instructions.BankAccount!.Iban.Should().Be("TR78 0006 7010 0000 0010 9510 61");
        instructions.BankAccount.Currency.Should().Be("USD");
    }
}
