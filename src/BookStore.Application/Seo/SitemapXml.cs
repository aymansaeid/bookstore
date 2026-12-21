using System.Text;
using System.Xml;
using BookStore.Application.Common;
using BookStore.Domain.Common;

namespace BookStore.Application.Seo;

/// Sitemap files (sitemaps.org). `paths` are storefront paths without a language
/// prefix, already encoded.
public static class SitemapXml
{
    /// The format allows 50,000 addresses and 50 MB per file. Every address also
    /// lists its other languages, and encoded Arabic is long: about 3 KB per page.
    public const int BooksPerFile = 2_000;

    private const string Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";
    private const string Xhtml = "http://www.w3.org/1999/xhtml";

    public static string Index(IEnumerable<string> fileUrls) => Write(xml =>
    {
        xml.WriteStartElement("sitemapindex", Ns);
        foreach (var url in fileUrls)
        {
            xml.WriteStartElement("sitemap", Ns);
            xml.WriteElementString("loc", Ns, url);
            xml.WriteEndElement();
        }
        xml.WriteEndElement();
    });

    public static string Urls(StoreOptions store, IReadOnlyList<Language> languages, IEnumerable<string> paths) => Write(xml =>
    {
        xml.WriteStartElement("urlset", Ns);
        if (languages.Count > 1)
            xml.WriteAttributeString("xmlns", "xhtml", null, Xhtml);

        foreach (var path in paths)
        {
            var versions = languages.Select(l => (Language: l, Url: PageUrl(store, l, path))).ToList();

            foreach (var version in versions)
            {
                xml.WriteStartElement("url", Ns);
                xml.WriteElementString("loc", Ns, version.Url);

                if (versions.Count > 1)
                {
                    foreach (var alternate in versions)
                        WriteAlternate(xml, alternate.Language.Code(), alternate.Url);
                    WriteAlternate(xml, "x-default", versions[0].Url);
                }

                xml.WriteEndElement();
            }
        }

        xml.WriteEndElement();
    });

    private static string PageUrl(StoreOptions store, Language language, string path) =>
        path == "/" && language.IsTranslatable()
            ? StorefrontLinks.For(store, Languages.Default, language.UrlPrefix())
            : StorefrontLinks.For(store, language, path);

    private static void WriteAlternate(XmlWriter xml, string code, string url)
    {
        xml.WriteStartElement("xhtml", "link", Xhtml);
        xml.WriteAttributeString("rel", "alternate");
        xml.WriteAttributeString("hreflang", code);
        xml.WriteAttributeString("href", url);
        xml.WriteEndElement();
    }

    private static string Write(Action<XmlWriter> content)
    {
        using var text = new Utf8StringWriter();
        using (var xml = XmlWriter.Create(text))
            content(xml);
        return text.ToString();
    }

    private sealed class Utf8StringWriter : StringWriter
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}
