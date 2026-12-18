namespace BookStore.Application.Payments;

/// Which payment methods checkout offers. While the card gateway is off,
/// orders are paid by bank transfer or cash on delivery and the store
/// confirms them by hand.
public sealed class PaymentMethodOptions
{
    public const string SectionName = "PaymentMethods";

    public bool CardEnabled { get; init; }
    public bool BankTransferEnabled { get; init; } = true;
    public bool CashOnDeliveryEnabled { get; init; } = true;

    /// How long a bank-transfer order holds its books before the sweep cancels it.
    public int TransferHoldHours { get; init; } = 48;

    /// ISO codes where the courier can collect cash. Empty = nowhere.
    public string[] CashOnDeliveryCountries { get; init; } = [];

    /// Highest order total allowed for cash on delivery. 0 = no limit.
    public decimal CashOnDeliveryMaxTotal { get; init; }

    /// International format, digits only (905551234567). Empty hides WhatsApp ordering.
    public string? WhatsAppNumber { get; init; }

    public BankAccountSettings BankAccount { get; init; } = new();
}

public sealed class BankAccountSettings
{
    public string AccountHolder { get; init; } = string.Empty;
    public string BankName { get; init; } = string.Empty;
    public string Iban { get; init; } = string.Empty;
    public string? Swift { get; init; }
}