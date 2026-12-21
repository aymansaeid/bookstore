using System.Globalization;
using BookStore.Application.Books;
using BookStore.Application.Catalog;
using BookStore.Application.Common;
using BookStore.Application.ReadingPaths;
using BookStore.Domain.Common;

namespace BookStore.Application.Seo;

/// Titles, descriptions and structured data per page type. Page titles must
/// match the storefront's <DocumentTitle>: Google reads the title after React
/// has rendered.
public sealed class PageMetaFactory(StoreOptions store, Language language)
{
    private const int MaxDescriptionLength = 160;

    /// Shorter book descriptions say too little for a search result: compose one.
    private const int MinDescriptionLength = 70;

    private string StoreName => store.NameIn(language);

    public PageMeta Home() => new(language, language == Language.Ar ? $"{StoreName} · Kitap Efendi" : StoreName)
    {
        Description = Pick(
            null, // index.html already has the Arabic one
            $"{StoreName}: the home of classical Arabic heritage books in Istanbul, in verified scholarly editions.",
            $"{StoreName}: İstanbul'da klasik Arapça ilim eserlerinin tahkikli baskıları."),
        CanonicalUrl = Url("/"),
        ImageUrl = Url("/apple-touch-icon.png", localized: false),
        StructuredData =
        [
            new Dictionary<string, object?>
            {
                ["@context"] = "https://schema.org",
                ["@type"] = "BookStore",
                ["name"] = StoreName,
                ["url"] = Url("/")
            }
        ]
    };

    /// A fixed page such as /paths. `title` null: the site name alone.
    public PageMeta Static(string path, string? title, bool indexable) => new(language, WithStore(title))
    {
        CanonicalUrl = indexable ? Url(path) : null
    };

    public PageMeta NotFound() => new(language, StoreName) { Exists = false };

    public PageMeta Book(PublicBookDto book)
    {
        var url = Url($"/books/{Uri.EscapeDataString(book.Slug)}");
        var image = Absolute(book.CoverImageUrl);
        var description = Summarize(book.Description);

        if (description is null || description.Length < MinDescriptionLength)
            description = Summarize(ComposeBookDescription(book));

        return new PageMeta(language, WithStore($"{book.Title} – {book.Author}"))
        {
            Description = description,
            CanonicalUrl = url,
            ImageUrl = image,
            OpenGraphType = "book",
            StructuredData = [BookData(book, url, image, description), Breadcrumbs(book, url)]
        };
    }

    public PageMeta Category(PublicCategoryDto category) => new(language, WithStore(category.Name))
    {
        Description = Summarize(category.Description) ?? Pick(
            $"تصفّح كتب {category.Name} المحققة في {StoreName}.",
            $"Browse {category.Name} books in verified editions at {StoreName}.",
            $"{StoreName}'de {category.Name} alanındaki tahkikli eserleri inceleyin."),
        CanonicalUrl = Url($"/category/{Uri.EscapeDataString(category.Slug)}")
    };

    public PageMeta Muhaqqiq(PublicMuhaqqiqDto muhaqqiq) => new(language, WithStore(muhaqqiq.Name))
    {
        Description = Summarize(muhaqqiq.Bio) ?? Pick(
            $"الكتب التي حققها {muhaqqiq.Name} والمتوفرة في {StoreName}.",
            $"Books edited by {muhaqqiq.Name}, available at {StoreName}.",
            $"{muhaqqiq.Name} tarafından tahkik edilen eserler {StoreName}'de."),
        CanonicalUrl = Url($"/muhaqqiq/{Uri.EscapeDataString(muhaqqiq.Slug)}"),
        OpenGraphType = "profile"
    };

    public PageMeta ReadingPath(ReadingPathSummaryDto path) => new(language, WithStore(path.Title))
    {
        Description = Summarize(path.Description),
        CanonicalUrl = Url($"/paths/{Uri.EscapeDataString(path.Slug)}"),
        ImageUrl = Absolute(path.Covers.FirstOrDefault()?.CoverThumbnailUrl)
    };

    /// One line of plain text, cut at a word, never in the middle of one.
    public static string? Summarize(string? text, int maxLength = MaxDescriptionLength)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;

        var line = string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (line.Length <= maxLength)
            return line;

        var cut = line.LastIndexOf(' ', maxLength - 1);
        return line[..(cut > 0 ? cut : maxLength - 1)].TrimEnd(' ', '،', ',', '.', '؛', ';', ':') + "…";
    }

    private string ComposeBookDescription(PublicBookDto book)
    {
        var editors = string.Join(Pick("، ", ", ", ", "), book.Muhaqqiqs.Select(m => m.Name));

        var facts = new List<string?>
        {
            Pick($"«{book.Title}» تأليف {book.Author}", $"{book.Title} by {book.Author}", $"{book.Title}, {book.Author}"),
            editors.Length == 0 ? null : Pick($"تحقيق {editors}", $"edited by {editors}", $"tahkik: {editors}"),
            book.Volumes is > 1 ? Pick($"عدد المجلدات: {book.Volumes}", $"{book.Volumes} volumes", $"{book.Volumes} cilt") : null,
            book.Publisher
        };

        var separator = Pick("، ", ", ", ", ")!;
        return string.Join(separator, facts.Where(f => !string.IsNullOrWhiteSpace(f))) + ". "
               + Pick($"اطلبه من {StoreName}.", $"Order it from {StoreName}.", $"{StoreName}'den sipariş verin.")
               + (string.IsNullOrWhiteSpace(book.Description) ? "" : " " + book.Description);
    }

    private Dictionary<string, object?> BookData(PublicBookDto book, string url, string? image, string? description)
    {
        var data = new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = new[] { "Product", "Book" },
            ["name"] = book.Title,
            ["author"] = new Dictionary<string, object?> { ["@type"] = "Person", ["name"] = book.Author },
            ["url"] = url,
            ["inLanguage"] = book.Language,
            ["numberOfPages"] = book.PageCount,
            ["offers"] = new Dictionary<string, object?>
            {
                ["@type"] = "Offer",
                ["url"] = url,
                ["price"] = book.Price.ToString("0.00", CultureInfo.InvariantCulture),
                ["priceCurrency"] = book.Currency,
                ["availability"] = book.InStock ? "https://schema.org/InStock" : "https://schema.org/OutOfStock",
                ["itemCondition"] = "https://schema.org/NewCondition"
            }
        };

        if (description is not null) data["description"] = description;
        if (image is not null) data["image"] = image;
        if (!string.IsNullOrWhiteSpace(book.Isbn)) data["isbn"] = book.Isbn;
        if (!string.IsNullOrWhiteSpace(book.Publisher))
            data["publisher"] = new Dictionary<string, object?> { ["@type"] = "Organization", ["name"] = book.Publisher };

        // Google rejects a rating with no reviews behind it.
        if (book is { ReviewCount: > 0, AverageRating: { } rating })
        {
            data["aggregateRating"] = new Dictionary<string, object?>
            {
                ["@type"] = "AggregateRating",
                ["ratingValue"] = rating.ToString("0.0", CultureInfo.InvariantCulture),
                ["reviewCount"] = book.ReviewCount
            };
        }

        return data;
    }

    private Dictionary<string, object?> Breadcrumbs(PublicBookDto book, string url)
    {
        var items = new List<(string Name, string Url)> { (Pick("الرئيسية", "Home", "Ana sayfa")!, Url("/")) };

        if (book.Category is { } category)
        {
            if (category.Parent is { } parent)
                items.Add((parent.Name, Url($"/category/{Uri.EscapeDataString(parent.Slug)}")));
            items.Add((category.Name, Url($"/category/{Uri.EscapeDataString(category.Slug)}")));
        }

        items.Add((book.Title, url));

        return new Dictionary<string, object?>
        {
            ["@context"] = "https://schema.org",
            ["@type"] = "BreadcrumbList",
            ["itemListElement"] = items.Select((item, index) => new Dictionary<string, object?>
            {
                ["@type"] = "ListItem",
                ["position"] = index + 1,
                ["name"] = item.Name,
                ["item"] = item.Url
            }).ToList()
        };
    }

    private string WithStore(string? title) => string.IsNullOrWhiteSpace(title) ? StoreName : $"{title} · {StoreName}";

    private string Url(string path, bool localized = true)
    {
        // "/en", not "/en/": the same address the storefront links to.
        if (localized && path == "/" && language.IsTranslatable())
            return StorefrontLinks.For(store, Language.Ar, language.UrlPrefix());

        return StorefrontLinks.For(store, localized ? language : Language.Ar, path);
    }

    /// Local uploads are "/uploads/…"; R2 images already have a full address.
    private string? Absolute(string? url) =>
        string.IsNullOrWhiteSpace(url) ? null : url.StartsWith('/') ? Url(url, localized: false) : url;

    private string? Pick(string? ar, string? en, string? tr) => language switch
    {
        Language.En => en,
        Language.Tr => tr,
        _ => ar
    };
}
