using BookStore.Domain.Common;

namespace BookStore.Application.Seo;

/// What search engines and link previews (WhatsApp, X, Facebook) read about one
/// storefront page. They get it in the HTML itself: most previews never run
/// JavaScript, so tags added by React would be invisible to them.
public sealed record PageMeta(Language Language, string Title)
{
    /// Null keeps the default description from index.html.
    public string? Description { get; init; }

    /// Null for pages that must not be indexed.
    public string? CanonicalUrl { get; init; }

    /// Absolute URL.
    public string? ImageUrl { get; init; }

    public string OpenGraphType { get; init; } = "website";

    /// schema.org objects, one script tag each.
    public IReadOnlyList<object> StructuredData { get; init; } = [];

    /// False: the page answers with a real 404, not a "200 OK, not found" page.
    public bool Exists { get; init; } = true;
}
