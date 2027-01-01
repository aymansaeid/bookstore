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

    /// Highest order total allowed for cash on delivery, in lira (cash on
    /// delivery is lira only). 0 = no limit.
    public decimal CashOnDeliveryMaxTotal { get; init; }

    /// International format, digits only (905551234567). Empty hides WhatsApp ordering.
    public string? WhatsAppNumber { get; init; }

    /// One account per currency: a lira order shows the lira IBAN, a dollar
    /// order the dollar IBAN. A currency without an account can't be paid
    /// by transfer. Keys: "TRY", "USD".
    public Dictionary<string, BankAccountSettings> BankAccounts { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public BankAccountSettings? AccountFor(string currency) =>
        BankAccounts.TryGetValue(currency, out var account) && !string.IsNullOrWhiteSpace(account.Iban) ? account : null;
}

public sealed class BankAccountSettings
{
    public string AccountHolder { get; init; } = string.Empty;
    public string BankName { get; init; } = string.Empty;
    public string Iban { get; init; } = string.Empty;
    public string? Swift { get; init; }
}