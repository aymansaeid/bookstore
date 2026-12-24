using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace BookStore.Application.Assistant;

public static class AiCostCalculator
{
    public static decimal Cost(AiUsage usage, AiPricing p)
    {
        var promptTokens = usage.InputTokens + usage.CacheReadTokens + usage.CacheWriteTokens;
        var multiplier = p.LongPromptThresholdTokens > 0 && promptTokens > p.LongPromptThresholdTokens
            ? p.LongPromptMultiplier
            : 1m;

        var perMillion =
            usage.InputTokens * p.InputPerMTok +
            usage.OutputTokens * p.OutputPerMTok +
            usage.CacheReadTokens * p.CacheReadPerMTok +
            usage.CacheWriteTokens * p.CacheWritePerMTok;

        return Math.Round(perMillion * multiplier / 1_000_000m, 6, MidpointRounding.AwayFromZero);
    }
}

/// The model refers to store books ONLY as [[book:ID]]. The server turns each
/// verified marker into the exact title from the database and drops the rest,
/// so a title the model made up can never reach the customer.
public static partial class BookMarkers
{
    [GeneratedRegex(@"\[\[book:(\d{1,9})\]\]")]
    private static partial Regex Marker();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex ExtraSpaces();

    public static IReadOnlyList<int> Extract(string text) =>
        Marker().Matches(text)
            .Select(m => int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
            .Distinct()
            .ToList();

    public static string Render(string text, IReadOnlyDictionary<int, string> verifiedTitles)
    {
        var rendered = Marker().Replace(text, m =>
        {
            var id = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            return verifiedTitles.TryGetValue(id, out var title) ? $"«{title}»" : string.Empty;
        });

        return ExtraSpaces().Replace(rendered, " ").Trim();
    }

    public static string Marker(int bookId) => $"[[book:{bookId}]]";
}

public static class IpHasher
{
    public static string Hash(string? ip, string salt)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes($"{salt}|{ip ?? "unknown"}"));
        return Convert.ToHexString(bytes)[..32];
    }
}

/// What «أفندي» says when it can't or won't call the model.
public sealed record AssistantTexts(
    string Unavailable, string BudgetExhausted, string DailyLimit,
    string ConversationFull, string Refused, string TooBroad)
{
    public static string Normalize(string? language) =>
        language?.Trim().ToLowerInvariant() is "en" or "tr" ? language.Trim().ToLowerInvariant() : "ar";

    public static AssistantTexts For(string language) => language switch
    {
        "en" => En,
        "tr" => Tr,
        _ => Ar
    };

    private static readonly AssistantTexts Ar = new(
        "أفندي غير متاح الآن. جرّب بعد قليل، أو تصفّح المكتبة مباشرة.",
        "أفندي في استراحة حتى بداية الشهر القادم. يمكنك تصفّح المكتبة، أو مراسلتنا عبر واتساب وسنساعدك بأنفسنا.",
        "وصلتَ إلى حدّ الأسئلة لهذا اليوم. أهلاً بك غداً، أو راسلنا عبر واتساب.",
        "طالت هذه المحادثة. ابدأ محادثة جديدة لنكمل.",
        "اعذرني، لا أستطيع المساعدة في هذا. أنا هنا للكتب والقراءة وطلبات المتجر.",
        "سؤالك واسع قليلاً. أخبرني بالموضوع ومستواك وميزانيتك، وسأقترح لك بدقة.");

    private static readonly AssistantTexts En = new(
        "Efendi isn't available right now. Please try again shortly, or browse the library.",
        "Efendi is resting until next month. Browse the library, or message us on WhatsApp and we'll help you ourselves.",
        "You've reached today's question limit. See you tomorrow, or message us on WhatsApp.",
        "This conversation is getting long. Start a new one and we'll continue.",
        "Sorry, I can't help with that. I'm here for books, reading and your orders.",
        "That's a broad question. Tell me the topic, your level and your budget, and I'll suggest precisely.");

    private static readonly AssistantTexts Tr = new(
        "Efendi şu anda kullanılamıyor. Biraz sonra tekrar deneyin veya kütüphaneye göz atın.",
        "Efendi gelecek aya kadar dinleniyor. Kütüphaneye göz atın ya da WhatsApp'tan yazın, size biz yardımcı olalım.",
        "Bugünkü soru sınırına ulaştınız. Yarın görüşmek üzere, ya da WhatsApp'tan yazın.",
        "Bu sohbet uzadı. Devam etmek için yeni bir sohbet başlatın.",
        "Üzgünüm, bu konuda yardımcı olamam. Kitaplar, okuma ve siparişler için buradayım.",
        "Sorunuz biraz geniş. Konuyu, seviyenizi ve bütçenizi söyleyin, size tam öneride bulunayım.");
}