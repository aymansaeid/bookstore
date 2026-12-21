using BookStore.Application.Seo;
using BookStore.Domain.Common;

namespace BookStore.Application.Common.Localization;

public static class RequestLanguage
{
    /// Admin endpoints are always Arabic: the admin panel is Arabic-only and a
    /// browser default ("en-US") must not turn admin search results English.
    ///
    /// Storefront pages say their language in the address (/en/books/…): a crawler
    /// or a shared link must get the same page whatever the browser prefers.
    public static Language Resolve(string? path, string? acceptLanguage) =>
        IsAdminPath(path) ? Languages.Default
        : IsApiPath(path) ? AcceptLanguage.Resolve(acceptLanguage)
        : StorefrontPath.Split(path).Language;

    private static bool IsApiPath(string? path) =>
        path is null || path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);

    public static bool IsAdminPath(string? path) =>
        path is not null
        && (path.Equals("/api/admin", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("/api/admin/", StringComparison.OrdinalIgnoreCase));
}