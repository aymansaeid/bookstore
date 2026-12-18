namespace BookStore.Domain.Orders;

public enum PaymentMethod
{
    Card = 0,
    BankTransfer = 1,
    CashOnDelivery = 2
}

/// Where the customer chose to finish: the order is always recorded on the
/// site; WhatsApp only means they also send it to us as a message.
public enum OrderChannel
{
    Website = 0,
    WhatsApp = 1
}

public static class PaymentMethodExtensions
{
    public static bool IsManual(this PaymentMethod method) =>
        method is PaymentMethod.BankTransfer or PaymentMethod.CashOnDelivery;
}