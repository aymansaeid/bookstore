using BookStore.Application.Orders.Checkout;
using BookStore.Domain.Orders;

namespace BookStore.Application.Payments;

public sealed record PaymentMethodOptionDto(PaymentMethod Method, bool Available, string? UnavailableReason);

public sealed record PaymentMethodsDto(
    IReadOnlyList<PaymentMethodOptionDto> Methods,
    int TransferHoldHours,
    decimal? CashOnDeliveryMaxTotal,
    bool WhatsAppOrdering);

public sealed record BankAccountDto(string AccountHolder, string BankName, string Iban, string? Swift);

/// What the customer needs after placing a manual order.
/// BankAccount is only filled while a transfer is still awaited.
public sealed record PaymentInstructionsDto(
    string OrderNumber,
    PaymentMethod PaymentMethod,
    OrderStatus Status,
    decimal Total,
    string Currency,
    DateTimeOffset? PaymentDueAtUtc,
    BankAccountDto? BankAccount,
    string TransferDescription,
    string? WhatsAppUrl);

public static class ManualPayments
{
    public static PaymentInstructionsDto Instructions(Order order, PaymentMethodOptions options)
    {
        var bank = options.BankAccount;

        return new PaymentInstructionsDto(
            order.OrderNumber,
            order.PaymentMethod,
            order.Status,
            order.Total.Amount,
            order.Total.Currency,
            order.PaymentDueAtUtc,
            order.CanReceiveTransfer ? new BankAccountDto(bank.AccountHolder, bank.BankName, bank.Iban, bank.Swift) : null,
            TransferDescription: order.OrderNumber,
            WhatsAppOrderMessage.BuildUrl(order, options));
    }

    public static CheckoutCartResponse ToCheckoutResponse(Order order, PaymentMethodOptions options) =>
        new(order.OrderNumber, CheckoutUrl: null, ExpiresAtUtc: order.PaymentDueAtUtc, Payment: Instructions(order, options));
}