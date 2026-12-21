using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Text.Unicode;
using BookStore.Domain.Common;

namespace BookStore.Application.Seo;

/// Puts a page's meta tags into the storefront's built index.html.
public static partial class StorefrontHtml
{
    // Arabic stays readable Arabic; anything that could close a tag is escaped.
    private static readonly HtmlEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.Create(UnicodeRanges.All) };

    public static string Render(string indexHtml, PageMeta meta, string siteName)
    {
        // MatchEvaluator, not a replacement string: "$1" in a title is just text.
        var html = TitleTag().Replace(indexHtml, _ => $"<title>{Html.Encode(meta.Title)}</title>", 1);

        if (meta.Description is not null)
            html = DescriptionTag().Replace(html, _ => Tag("name", "description", meta.Description), 1);

        if (meta.Language != Languages.Default)
        {
            var direction = meta.Language.IsRightToLeft() ? "rtl" : "ltr";
            html = HtmlTag().Replace(html, _ => $"<html lang=\"{meta.Language.Code()}\" dir=\"{direction}\">", 1);
        }

        var end = html.IndexOf("</head>", StringComparison.OrdinalIgnoreCase);
        return end < 0 ? html : html.Insert(end, HeadTags(meta, siteName));
    }

    private static string HeadTags(PageMeta meta, string siteName)
    {
        var head = new StringBuilder();

        if (meta.CanonicalUrl is null || !meta.Exists)
            return head.AppendLine(Tag("name", "robots", "noindex")).ToString();

        head.AppendLine($"<link rel=\"canonical\" href=\"{Html.Encode(meta.CanonicalUrl)}\" />");
        head.AppendLine(Tag("property", "og:site_name", siteName));
        head.AppendLine(Tag("property", "og:type", meta.OpenGraphType));
        head.AppendLine(Tag("property", "og:title", meta.Title));
        head.AppendLine(Tag("property", "og:url", meta.CanonicalUrl));
        head.AppendLine(Tag("property", "og:locale", meta.Language switch
        {
            Language.En => "en_GB",
            Language.Tr => "tr_TR",
            _ => "ar_AR"
        }));

        if (meta.Description is not null)
            head.AppendLine(Tag("property", "og:description", meta.Description));
        if (meta.ImageUrl is not null)
            head.AppendLine(Tag("property", "og:image", meta.ImageUrl));

        head.AppendLine(Tag("name", "twitter:card", meta.ImageUrl is null ? "summary" : "summary_large_image"));

        foreach (var data in meta.StructuredData)
            head.AppendLine($"<script type=\"application/ld+json\">{JsonSerializer.Serialize(data, Json)}</script>");

        return head.ToString();
    }

    private static string Tag(string attribute, string name, string content) =>
        $"<meta {attribute}=\"{name}\" content=\"{Html.Encode(content)}\" />";

    [GeneratedRegex("<title>.*?</title>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex TitleTag();

    [GeneratedRegex("<meta\\s+name=\"description\".*?/?>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex DescriptionTag();

    [GeneratedRegex("<html[^>]*>", RegexOptions.IgnoreCase)]
    private static partial Regex HtmlTag();
}
