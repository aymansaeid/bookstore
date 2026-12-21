using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using BookStore.Application.Books;
using BookStore.Application.Catalog;
using BookStore.Application.Common;
using BookStore.Application.Common.Localization;
using BookStore.Application.Seo;
using BookStore.Domain.Common;
using FluentAssertions;

namespace BookStore.Application.Tests.Seo;

public class StorefrontSeoTests
{
    private const string Index =
        """
        <!doctype html>
        <html lang="ar" dir="rtl">
          <head>
            <meta
              name="description"
              content="الوصف الافتراضي"
            />
            <title>كتاب أفندي</title>
          </head>
          <body><div id="root"></div></body>
        </html>
        """;

    private static readonly StoreOptions Store = new()
    {
        Name = "كتاب أفندي",
        LocalizedNames = new() { ["en"] = "Kitap Efendi" },
        StorefrontBaseUrl = "https://shop.example"
    };

    private static PublicBookDto Book(
        string title = "زاد المعاد", string description = "", string? cover = "/uploads/books/a.webp",
        bool inStock = true, int reviews = 0) =>
        new(1, "زاد-المعاد", title, null, "ابن القيم", "9789953", description, "Hardcover", 2400, "ar",
            "مؤسسة الرسالة", null, 1, 1, 1, 1, 2400m, "TRY", inStock, cover, [], reviews > 0 ? 4.8m : null, reviews,
            new BookCategoryDto(2, "شروح", "شروح الحديث", new CategoryRefDto(1, "الحديث", "الحديث")),
            [new MuhaqqiqRefDto(1, "x", "شعيب الأرناؤوط")], null, 6, null, null, null, false, [], [], null, null, null,
            null, null, title, "ابن القيم", null);

    private static string Render(PageMeta meta) => StorefrontHtml.Render(Index, meta, "كتاب أفندي");

    private static JsonElement ProductData(string html) => JsonDocument.Parse(
        Regex.Match(html, "<script type=\"application/ld\\+json\">(.*?)</script>").Groups[1].Value).RootElement;

    [Fact]
    public void Book_GetsItsOwnTitleDescriptionAndPreview()
    {
        var html = Render(new PageMetaFactory(Store, Language.Ar).Book(Book()));

        html.Should().Contain("<title>زاد المعاد – ابن القيم · كتاب أفندي</title>")
            .And.NotContain("الوصف الافتراضي")
            .And.Contain("تحقيق شعيب الأرناؤوط")
            .And.Contain("<meta property=\"og:image\" content=\"https://shop.example/uploads/books/a.webp\" />")
            .And.Contain("<link rel=\"canonical\" href=\"https://shop.example/books/%D8%B2");
        Regex.Count(html, "name=\"description\"").Should().Be(1);
        Regex.Count(html, "<title>").Should().Be(1);
    }

    [Fact]
    public void ImagesOnTheirOwnDomain_KeepTheirAddress() =>
        new PageMetaFactory(Store, Language.En).Book(Book(cover: "https://cdn.example/books/a.webp"))
            .ImageUrl.Should().Be("https://cdn.example/books/a.webp");

    [Fact]
    public void ProductData_HasPriceAndAvailability_AndNoRatingWithoutReviews()
    {
        var factory = new PageMetaFactory(Store, Language.Ar);

        var data = ProductData(Render(factory.Book(Book(inStock: false))));
        data.GetProperty("offers").GetProperty("price").GetString().Should().Be("2400.00");
        data.GetProperty("offers").GetProperty("availability").GetString().Should().EndWith("OutOfStock");
        data.TryGetProperty("aggregateRating", out _).Should().BeFalse();

        ProductData(Render(factory.Book(Book(reviews: 3)))).GetProperty("aggregateRating")
            .GetProperty("reviewCount").GetInt32().Should().Be(3);
    }

    [Fact]
    public void TextFromTheDatabase_CantBreakOutOfTheTags()
    {
        var html = Render(new PageMetaFactory(Store, Language.Ar)
            .Book(Book("</title><script>alert(1)</script>", "\"><img src=x onerror=alert(1)> $1 " + new string('ا', 80))));

        html.Should().NotContain("<script>alert").And.NotContain("<img");
        ProductData(html).GetProperty("name").GetString().Should().Be("</title><script>alert(1)</script>");
    }

    [Fact]
    public void EnglishPage_IsLeftToRight_WithItsOwnAddress()
    {
        var html = Render(new PageMetaFactory(Store, Language.En).Home());

        html.Should().Contain("<html lang=\"en\" dir=\"ltr\">").And.Contain("href=\"https://shop.example/en\"");
    }

    [Fact]
    public void MissingPage_IsNotIndexed() =>
        Render(new PageMetaFactory(Store, Language.Ar).NotFound())
            .Should().Contain("content=\"noindex\"").And.NotContain("canonical");

    [Fact]
    public void LongDescription_IsCutAtAWord()
    {
        var summary = PageMetaFactory.Summarize(string.Join(" ", Enumerable.Repeat("كلمة", 100)))!;

        summary.Length.Should().BeLessThanOrEqualTo(160);
        summary.Should().EndWith("كلمة…");
    }

    [Theory]
    [InlineData("/", Language.Ar, "/")]
    [InlineData("/en", Language.En, "/")]
    [InlineData("/tr/books/x", Language.Tr, "/books/x")]
    [InlineData("/english", Language.Ar, "/english")]
    public void LanguageComesFromTheAddress(string path, Language language, string rest) =>
        StorefrontPath.Split(path).Should().Be((language, rest));

    [Fact]
    public void Pages_IgnoreTheBrowserLanguage_ButTheApiUsesIt()
    {
        RequestLanguage.Resolve("/books/x", "en-US").Should().Be(Language.Ar);
        RequestLanguage.Resolve("/tr/books/x", "en-US").Should().Be(Language.Tr);
        RequestLanguage.Resolve("/api/books/x", "en-US").Should().Be(Language.En);
        RequestLanguage.Resolve("/api/admin/books", "en-US").Should().Be(Language.Ar);
    }

    [Fact]
    public void Sitemap_ListsEveryLanguage_WithItsAlternates()
    {
        XNamespace ns = "http://www.sitemaps.org/schemas/sitemap/0.9", xhtml = "http://www.w3.org/1999/xhtml";

        var xml = XDocument.Parse(SitemapXml.Urls(Store, [Language.Ar, Language.En], ["/", "/books/a"]));

        xml.Descendants(ns + "loc").Select(e => e.Value).Should().Equal(
            "https://shop.example/", "https://shop.example/en",
            "https://shop.example/books/a", "https://shop.example/en/books/a");
        xml.Descendants(ns + "url").First().Elements(xhtml + "link").Select(e => (string)e.Attribute("hreflang")!)
            .Should().Equal("ar", "en", "x-default");
    }

    [Fact]
    public void ArabicOnlySitemap_HasNoAlternates() =>
        SitemapXml.Urls(Store, [Language.Ar], ["/books/a"]).Should().NotContain("hreflang")
            .And.StartWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>");
}
