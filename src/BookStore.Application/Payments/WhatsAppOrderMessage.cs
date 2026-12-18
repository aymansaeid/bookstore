using BookStore.Application.Emails;
using BookStore.Domain.Common;
using BookStore.Domain.Orders;
using System.Text;

namespace BookStore.Application.Payments;

/// The message the customer sends us on WhatsApp after placing the order.
/// Built on the server, in the order's language, from the SAVED order: the
/// numbers in it are the invoice's, never what the browser showed.
public static class WhatsAppOrderMessage
{
    private const int MaxLines = 25;
    private const int MaxTitleLength = 70;

    public static string? BuildUrl(Order order, PaymentMethodOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.WhatsAppNumber))
            return null;

        return $"https://wa.me/{options.WhatsAppNumber.Trim()}?text={Uri.EscapeDataString(BuildText(order))}";
    }

    public static string BuildText(Order order)
    {
        var t = Texts.For(order.Language);
        var money = OrderEmailTemplates.MoneyFormatter(order.Total.Currency);
        var sb = new StringBuilder();
        void Line(string s = "") => sb.Append(s).Append('\n');

        Line(t.Greeting);
        Line($"{t.OrderNumber}: {order.OrderNumber}");

        if (order.ShippingMethodCode == "pickup")
            Line(t.Pickup);
        else
            Line($"{t.Country}: {CountryName(order.ShippingAddress.CountryCode, t)} — {order.ShippingAddress.City}");

        Line($"{t.Payment}: {t.Method(order.PaymentMethod)}");
        Line($"{t.Shipping}: {(order.ShippingCost.Amount == 0 ? t.Free : money(order.ShippingCost.Amount))}");
        Line();
        Line($"{t.Books}:");

        var number = 0;
        foreach (var line in order.Lines.Take(MaxLines))
            Line($"{++number}. {Shorten(line.BookTitleSnapshot)} × {line.Quantity}");

        var extra = order.Lines.Count() - MaxLines;
        if (extra > 0)
            Line($"… +{extra}");

        Line();
        if (order.DiscountAmount.Amount > 0)
            Line($"{t.Discount}: −{money(order.DiscountAmount.Amount)}");

        sb.Append($"{t.Total}: {money(order.Total.Amount)}");
        return sb.ToString();
    }

    private static string Shorten(string title) =>
        title.Length <= MaxTitleLength ? title : title[..(MaxTitleLength - 1)] + "…";

    private static string CountryName(string code, Texts t) =>
        Countries.TryGetValue(code.ToUpperInvariant(), out var names) ? t.Pick(names) : code.ToUpperInvariant();

    private static readonly Dictionary<string, (string Ar, string En, string Tr)> Countries = new()
    {
        ["TR"] = ("تركيا", "Türkiye", "Türkiye"),
        ["SA"] = ("السعودية", "Saudi Arabia", "Suudi Arabistan"),
        ["AE"] = ("الإمارات", "UAE", "BAE"),
        ["QA"] = ("قطر", "Qatar", "Katar"),
        ["KW"] = ("الكويت", "Kuwait", "Kuveyt"),
        ["BH"] = ("البحرين", "Bahrain", "Bahreyn"),
        ["OM"] = ("عُمان", "Oman", "Umman"),
        ["JO"] = ("الأردن", "Jordan", "Ürdün"),
        ["IQ"] = ("العراق", "Iraq", "Irak"),
        ["SY"] = ("سوريا", "Syria", "Suriye"),
        ["LB"] = ("لبنان", "Lebanon", "Lübnan"),
        ["EG"] = ("مصر", "Egypt", "Mısır"),
        ["DE"] = ("ألمانيا", "Germany", "Almanya"),
        ["NL"] = ("هولندا", "Netherlands", "Hollanda"),
        ["GB"] = ("بريطانيا", "United Kingdom", "Birleşik Krallık"),
        ["FR"] = ("فرنسا", "France", "Fransa"),
        ["US"] = ("أمريكا", "United States", "ABD")
    };

    private sealed record Texts(
        string Greeting, string OrderNumber, string Country, string Pickup, string Payment,
        string Shipping, string Free, string Books, string Discount, string Total,
        string Transfer, string Cod, string Card, int Index)
    {
        public string Method(PaymentMethod m) => m switch
        {
            PaymentMethod.BankTransfer => Transfer,
            PaymentMethod.CashOnDelivery => Cod,
            _ => Card
        };

        public string Pick((string Ar, string En, string Tr) n) => Index switch { 1 => n.En, 2 => n.Tr, _ => n.Ar };

        public static Texts For(Language language) => language switch
        {
            Language.En => En,
            Language.Tr => Tr,
            _ => Ar
        };

        private static readonly Texts Ar = new(
            "السلام عليكم، أرغب بتأكيد طلبي:", "رقم الطلب", "الدولة", "الاستلام: من المكتبة", "طريقة الدفع",
            "الشحن", "مجاني", "الكتب", "الخصم", "المجموع",
            "تحويل بنكي (IBAN)", "الدفع عند الاستلام", "بطاقة", 0);

        private static readonly Texts En = new(
            "Hello, I'd like to confirm my order:", "Order number", "Country", "Pickup: at the shop", "Payment",
            "Shipping", "Free", "Books", "Discount", "Total",
            "Bank transfer (IBAN)", "Cash on delivery", "Card", 1);

        private static readonly Texts Tr = new(
            "Merhaba, siparişimi onaylamak istiyorum:", "Sipariş no", "Ülke", "Teslimat: Mağazadan teslim", "Ödeme",
            "Kargo", "Ücretsiz", "Kitaplar", "İndirim", "Toplam",
            "Havale/EFT (IBAN)", "Kapıda ödeme", "Kart", 2);
    }
}