using BookStore.Application.Abstractions.Emails;
using BookStore.Application.Common;
using BookStore.Application.Payments;
using BookStore.Domain.Common;
using BookStore.Domain.Orders;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace BookStore.Application.Emails;

/// The invoice a manual order gets the moment it's placed, the "it lapsed"
/// email for an unpaid transfer, and the store's "new order" alert.
public static class ManualPaymentEmailTemplates
{
    public static EmailMessage OrderPlaced(Order order, StoreOptions store, PaymentMethodOptions options)
    {
        var c = Copy.For(order.Language);
        var money = OrderEmailTemplates.MoneyFormatter(order.Total.Currency);
        var whatsAppUrl = WhatsAppOrderMessage.BuildUrl(order, options);

        var html = new StringBuilder()
            .Append(Heading(c.PlacedHeading))
            .Append(Paragraph(string.Format(c.PlacedIntro, Strong(order.OrderNumber))))
            .Append(LinesTable(order, c, money))
            .Append(TotalsTable(order, c, money))
            .Append(PaymentBlock(order, c, money, store, options))
            .Append(Button(TrackUrl(store, order), c.TrackButton, primary: true));

        if (whatsAppUrl is not null)
            html.Append(Button(whatsAppUrl, c.WhatsAppButton, primary: false));

        html.Append(Muted(c.CancelNote)).Append(AddressBlock(order, c));

        var text = new StringBuilder()
            .AppendLine(c.PlacedHeading)
            .AppendLine(StripTags(string.Format(c.PlacedIntro, order.OrderNumber)))
            .AppendLine();
        foreach (var l in order.Lines)
            text.AppendLine($"- {l.BookTitleSnapshot} x{l.Quantity}  {money(l.LineTotal.Amount)}");
        text.AppendLine().AppendLine($"{c.Total}: {money(order.Total.Amount)}").AppendLine()
            .AppendLine(StripTags(PaymentBlock(order, c, money, store, options)))
            .AppendLine().AppendLine($"{c.TrackButton}: {TrackUrl(store, order)}");

        return new EmailMessage(
            order.CustomerEmail,
            string.Format(c.PlacedSubject, order.OrderNumber),
            EmailLayout.Wrap(store, order.Language, html.ToString()),
            text.ToString());
    }

    public static EmailMessage PaymentExpired(Order order, StoreOptions store)
    {
        var c = Copy.For(order.Language);
        var shopUrl = $"{store.StorefrontBaseUrl.TrimEnd('/')}{Prefix(order.Language)}/";

        var html = Heading(c.ExpiredHeading)
                   + Paragraph(string.Format(c.ExpiredBody, Strong(order.OrderNumber)))
                   + Button(shopUrl, c.ShopAgainButton, primary: true);

        return new EmailMessage(
            order.CustomerEmail,
            string.Format(c.ExpiredSubject, order.OrderNumber),
            EmailLayout.Wrap(store, order.Language, html),
            $"{c.ExpiredHeading}\n\n{StripTags(string.Format(c.ExpiredBody, order.OrderNumber))}\n\n{shopUrl}");
    }

    /// Admins always read Arabic.
    public static EmailMessage NewOrderForAdmin(string adminEmail, Order order, StoreOptions store)
    {
        var money = OrderEmailTemplates.MoneyFormatter(order.Total.Currency);
        var a = order.ShippingAddress;
        var isCod = order.PaymentMethod == PaymentMethod.CashOnDelivery;
        var method = isCod ? "الدفع عند الاستلام" : "تحويل بنكي";
        var todo = isCod
            ? "اتصل بالعميل لتأكيد الطلب، ثم اضغط «تأكيد الطلب» في لوحة الإدارة."
            : "انتظر وصول التحويل، ثم اضغط «وصل التحويل» في لوحة الإدارة. يُلغى الطلب تلقائياً عند انتهاء المهلة.";
        var adminUrl = $"{store.AdminBaseUrl.TrimEnd('/')}/orders/{order.Id}";

        var rows = new StringBuilder()
            .Append(Row("العميل", E(a.RecipientName)))
            .Append(Row("الهاتف", $"<span dir=\"ltr\">{E(a.Phone)}</span>"))
            .Append(Row("البريد", E(order.CustomerEmail)))
            .Append(Row("المدينة", $"{E(a.City)} — {E(a.CountryCode)}"))
            .Append(Row("الدفع", method))
            .Append(Row("القناة", order.Channel == OrderChannel.WhatsApp ? "واتساب" : "الموقع"))
            .Append(Row("المجموع", Strong(money(order.Total.Amount))));

        var html = Heading($"طلب جديد {E(order.OrderNumber)}")
                   + Paragraph(todo)
                   + $"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px;margin:8px 0 16px;\">{rows}</table>"
                   + LinesTable(order, Copy.For(Language.Ar), money)
                   + Button(adminUrl, "افتح الطلب", primary: true);

        return new EmailMessage(
            adminEmail,
            $"طلب جديد {order.OrderNumber} · {method} · {money(order.Total.Amount)}",
            EmailLayout.Wrap(store, Language.Ar, html),
            $"طلب جديد {order.OrderNumber}\n{method} — {money(order.Total.Amount)}\n{a.RecipientName} {a.Phone}\n{todo}\n{adminUrl}");
    }

    // ---------- blocks ----------

    private static string PaymentBlock(
        Order order, Copy c, Func<decimal, string> money, StoreOptions store, PaymentMethodOptions options)
    {
        var total = Strong(money(order.Total.Amount));

        if (order.PaymentMethod == PaymentMethod.CashOnDelivery)
            return Box(c.CodTitle, Paragraph(string.Format(c.CodInstructions, total)));

        // The account in the order's currency. Checkout refuses a transfer
        // in a currency without one, so this is only null after a config change.
        var bank = options.AccountFor(order.Total.Currency);
        var due = order.PaymentDueAtUtc is { } d ? LocalTime(d, store) : "—";
        if (bank is null)
            return Box(c.TransferTitle, Paragraph(string.Format(c.TransferInstructions, total, Strong(due))));

        var rows = new StringBuilder()
            .Append(Row(c.AccountHolder, E(bank.AccountHolder)))
            .Append(Row(c.BankName, E(bank.BankName)))
            .Append(Row(c.Iban, $"<strong dir=\"ltr\" style=\"font-family:monospace;font-size:15px;\">{E(bank.Iban)}</strong>"));
        if (!string.IsNullOrWhiteSpace(bank.Swift))
            rows.Append(Row(c.Swift, $"<span dir=\"ltr\">{E(bank.Swift)}</span>"));

        return Box(c.TransferTitle,
            Paragraph(string.Format(c.TransferInstructions, total, Strong(due)))
            + $"<table role=\"presentation\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px;margin:8px 0;\">{rows}</table>"
            + Paragraph(string.Format(c.TransferDescription, Strong(order.OrderNumber)))
            + Paragraph(string.Format(c.TransferDeadlineNote, options.TransferHoldHours)));
    }

    private static string LinesTable(Order order, Copy c, Func<decimal, string> money)
    {
        var sb = new StringBuilder(
            "<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px;border-collapse:collapse;margin:16px 0 8px;\">")
            .Append($"<tr style=\"color:#78716c;\"><td style=\"padding:6px 0;border-bottom:1px solid #e7e5e4;\">{c.Book}</td>")
            .Append($"<td style=\"padding:6px 8px;border-bottom:1px solid #e7e5e4;text-align:center;\">{c.Qty}</td>")
            .Append($"<td style=\"padding:6px 0;border-bottom:1px solid #e7e5e4;text-align:end;\">{c.Amount}</td></tr>");

        foreach (var l in order.Lines)
            sb.Append($"<tr><td style=\"padding:8px 0;border-bottom:1px solid #f5f5f4;\">{E(l.BookTitleSnapshot)}</td>")
              .Append($"<td style=\"padding:8px;border-bottom:1px solid #f5f5f4;text-align:center;\">{l.Quantity}</td>")
              .Append($"<td style=\"padding:8px 0;border-bottom:1px solid #f5f5f4;text-align:end;white-space:nowrap;\">{E(money(l.LineTotal.Amount))}</td></tr>");

        return sb.Append("</table>").ToString();
    }

    private static string TotalsTable(Order order, Copy c, Func<decimal, string> money)
    {
        var sb = new StringBuilder("<table role=\"presentation\" width=\"100%\" cellpadding=\"0\" cellspacing=\"0\" style=\"font-size:14px;\">")
            .Append(TotalRow(c.Subtotal, money(order.Subtotal.Amount)));
        if (order.DiscountAmount.Amount > 0)
            sb.Append(TotalRow(c.Discount, "−" + money(order.DiscountAmount.Amount)));
        sb.Append(TotalRow(c.Shipping, order.ShippingCost.Amount == 0 ? c.FreeShipping : money(order.ShippingCost.Amount)));
        if (order.GiftWrap)
            sb.Append(TotalRow(c.GiftWrap, money(order.GiftWrapFee.Amount)));
        sb.Append(TotalRow(c.Total, money(order.Total.Amount), bold: true));
        return sb.Append("</table>").ToString();
    }

    private static string AddressBlock(Order order, Copy c)
    {
        var a = order.ShippingAddress;
        var parts = new[] { a.RecipientName, a.Line1, a.Line2, $"{a.City} {a.PostalCode}", a.StateOrProvince, a.CountryCode }
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(E);
        return $"<p style=\"margin:24px 0 8px;font-weight:600;\">{c.ShippingTo}</p><p style=\"margin:0;color:#57534e;\">{string.Join("<br>", parts)}</p>";
    }

    // ---------- helpers ----------

    private static string E(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
    private static string Strong(string value) => $"<strong>{E(value)}</strong>";
    private static string Heading(string text) => $"<h1 style=\"margin:0 0 16px;font-size:22px;\">{text}</h1>";
    private static string Paragraph(string html) => $"<p style=\"margin:0 0 12px;\">{html}</p>";
    private static string Muted(string html) => $"<p style=\"margin:16px 0 0;color:#78716c;font-size:13px;\">{html}</p>";

    private static string Row(string label, string valueHtml) =>
        $"<tr><td style=\"padding:4px 0;padding-inline-end:16px;color:#78716c;white-space:nowrap;\">{label}</td><td style=\"padding:4px 0;\">{valueHtml}</td></tr>";

    private static string TotalRow(string label, string value, bool bold = false)
    {
        var weight = bold ? "font-weight:700;font-size:16px;" : "";
        return $"<tr><td style=\"padding:4px 0;{weight}\">{label}</td><td style=\"padding:4px 0;text-align:end;white-space:nowrap;{weight}\">{E(value)}</td></tr>";
    }

    private static string Box(string title, string innerHtml) =>
        $"<div style=\"margin:20px 0;padding:16px;border:1px solid #e7e5e4;border-radius:12px;background:#faf8f5;\">" +
        $"<p style=\"margin:0 0 10px;font-weight:700;\">{title}</p>{innerHtml}</div>";

    private static string Button(string url, string text, bool primary)
    {
        var style = primary
            ? "background:#dc2626;color:#ffffff;"
            : "background:#ffffff;color:#1c1917;border:1px solid #d6d3d1;";
        return $"<p style=\"margin:20px 0 0;\"><a href=\"{E(url)}\" style=\"display:inline-block;padding:12px 22px;border-radius:10px;text-decoration:none;font-weight:600;{style}\">{text}</a></p>";
    }

    private static string StripTags(string html) => WebUtility.HtmlDecode(Regex.Replace(html, "<[^>]+>", " ")).Trim();

    private static string Prefix(Language language) => language switch
    {
        Language.En => "/en",
        Language.Tr => "/tr",
        _ => ""
    };

    private static string TrackUrl(StoreOptions store, Order order) =>
        $"{store.StorefrontBaseUrl.TrimEnd('/')}{Prefix(order.Language)}/track?order={Uri.EscapeDataString(order.OrderNumber)}";

    private static string LocalTime(DateTimeOffset utc, StoreOptions store)
    {
        try
        {
            var zone = TimeZoneInfo.FindSystemTimeZoneById(store.TimeZoneId);
            return TimeZoneInfo.ConvertTime(utc, zone).ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentNullException)
        {
            return utc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
        }
    }

    // ---------- copy ----------

    private sealed record Copy(
        string PlacedSubject, string PlacedHeading, string PlacedIntro,
        string Book, string Qty, string Amount,
        string Subtotal, string Discount, string Shipping, string FreeShipping, string GiftWrap, string Total,
        string TransferTitle, string TransferInstructions,
        string AccountHolder, string BankName, string Iban, string Swift,
        string TransferDescription, string TransferDeadlineNote,
        string CodTitle, string CodInstructions,
        string TrackButton, string WhatsAppButton, string CancelNote, string ShippingTo,
        string ExpiredSubject, string ExpiredHeading, string ExpiredBody, string ShopAgainButton)
    {
        public static Copy For(Language language) => language switch
        {
            Language.En => En,
            Language.Tr => Tr,
            _ => Ar
        };

        private static readonly Copy Ar = new(
            PlacedSubject: "استلمنا طلبك {0}",
            PlacedHeading: "شكراً لك، استلمنا طلبك",
            PlacedIntro: "هذه فاتورة الطلب {0}. احتفظ بها، وتجد طريقة الدفع في الأسفل.",
            Book: "الكتاب", Qty: "الكمية", Amount: "المبلغ",
            Subtotal: "مجموع الكتب", Discount: "الخصم", Shipping: "الشحن", FreeShipping: "مجاني",
            GiftWrap: "تغليف الهدية", Total: "الإجمالي",
            TransferTitle: "طريقة الدفع: تحويل بنكي (IBAN)",
            TransferInstructions: "حوّل مبلغ {0} إلى الحساب التالي قبل {1} (بتوقيت إسطنبول):",
            AccountHolder: "اسم صاحب الحساب", BankName: "البنك", Iban: "IBAN", Swift: "SWIFT",
            TransferDescription: "اكتب رقم الطلب {0} في وصف التحويل، حتى نطابق الدفعة مع طلبك بسرعة.",
            TransferDeadlineNote: "الكتب محجوزة لك {0} ساعة. إذا لم يصل التحويل خلالها يُلغى الطلب تلقائياً وتعود الكتب إلى المخزون.",
            CodTitle: "طريقة الدفع: الدفع عند الاستلام",
            CodInstructions: "ستدفع {0} عند استلام الطلب. سنتواصل معك هاتفياً أو عبر واتساب لتأكيد الطلب قبل شحنه.",
            TrackButton: "تتبّع طلبك", WhatsAppButton: "راسلنا عبر واتساب",
            CancelNote: "طلبت بالخطأ؟ يمكنك إلغاء الطلب من صفحة تتبّع الطلب ما دام لم يُشحن بعد.",
            ShippingTo: "عنوان التوصيل",
            ExpiredSubject: "أُلغي الطلب {0}",
            ExpiredHeading: "أُلغي طلبك",
            ExpiredBody: "لم يصلنا تحويل الطلب {0} في الموعد، فألغيناه وأعدنا الكتب إلى المخزون. إذا كنت قد حوّلت المبلغ فعلاً، راسلنا وسنرتّب الأمر فوراً.",
            ShopAgainButton: "تصفّح المكتبة");

        private static readonly Copy En = new(
            PlacedSubject: "We received your order {0}",
            PlacedHeading: "Thank you, we received your order",
            PlacedIntro: "This is the invoice for order {0}. Please keep it; how to pay is below.",
            Book: "Book", Qty: "Qty", Amount: "Amount",
            Subtotal: "Books", Discount: "Discount", Shipping: "Shipping", FreeShipping: "Free",
            GiftWrap: "Gift wrap", Total: "Total",
            TransferTitle: "Payment: bank transfer (IBAN)",
            TransferInstructions: "Please transfer {0} to the account below before {1} (Istanbul time):",
            AccountHolder: "Account holder", BankName: "Bank", Iban: "IBAN", Swift: "SWIFT",
            TransferDescription: "Write the order number {0} in the transfer description so we can match your payment quickly.",
            TransferDeadlineNote: "Your books are held for {0} hours. If the transfer doesn't arrive in time, the order is cancelled automatically.",
            CodTitle: "Payment: cash on delivery",
            CodInstructions: "You'll pay {0} when the order arrives. We'll call or message you on WhatsApp to confirm it before shipping.",
            TrackButton: "Track your order", WhatsAppButton: "Message us on WhatsApp",
            CancelNote: "Ordered by mistake? You can cancel from the order tracking page until it ships.",
            ShippingTo: "Shipping to",
            ExpiredSubject: "Order {0} cancelled",
            ExpiredHeading: "Your order was cancelled",
            ExpiredBody: "We didn't receive the transfer for order {0} in time, so it was cancelled and the books went back on the shelf. If you did send the money, message us and we'll sort it out right away.",
            ShopAgainButton: "Browse the shop");

        private static readonly Copy Tr = new(
            PlacedSubject: "Siparişiniz alındı: {0}",
            PlacedHeading: "Teşekkürler, siparişinizi aldık",
            PlacedIntro: "{0} numaralı siparişinizin faturası aşağıdadır. Ödeme bilgileri en altta.",
            Book: "Kitap", Qty: "Adet", Amount: "Tutar",
            Subtotal: "Ara toplam", Discount: "İndirim", Shipping: "Kargo", FreeShipping: "Ücretsiz",
            GiftWrap: "Hediye paketi", Total: "Toplam",
            TransferTitle: "Ödeme yöntemi: Havale / EFT (IBAN)",
            TransferInstructions: "{0} tutarını {1} tarihine kadar (İstanbul saati) aşağıdaki hesaba gönderin:",
            AccountHolder: "Alıcı", BankName: "Banka", Iban: "IBAN", Swift: "SWIFT",
            TransferDescription: "Açıklama kısmına sipariş numarasını ({0}) yazın.",
            TransferDeadlineNote: "Kitaplar {0} saat sizin için ayrıldı. Bu sürede ödeme ulaşmazsa sipariş otomatik olarak iptal edilir.",
            CodTitle: "Ödeme yöntemi: Kapıda ödeme",
            CodInstructions: "Siparişi teslim alırken {0} ödeyeceksiniz. Göndermeden önce onay için sizi arayacağız veya WhatsApp'tan yazacağız.",
            TrackButton: "Siparişi takip et", WhatsAppButton: "WhatsApp'tan yazın",
            CancelNote: "Yanlışlıkla mı sipariş verdiniz? Kargoya verilmeden önce sipariş takip sayfasından iptal edebilirsiniz.",
            ShippingTo: "Teslimat adresi",
            ExpiredSubject: "{0} numaralı sipariş iptal edildi",
            ExpiredHeading: "Siparişiniz iptal edildi",
            ExpiredBody: "{0} numaralı sipariş için ödeme zamanında ulaşmadığından sipariş iptal edildi ve kitaplar stoğa döndü. Ödemeyi yaptıysanız bize yazın, hemen ilgilenelim.",
            ShopAgainButton: "Kitaplara göz at");
    }
}