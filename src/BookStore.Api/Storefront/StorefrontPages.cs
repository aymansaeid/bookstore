using BookStore.Application.Books.Queries;
using BookStore.Application.Catalog.Queries;
using BookStore.Application.Common;
using BookStore.Application.ReadingPaths;
using BookStore.Application.Seo;
using BookStore.Domain.Common;
using MediatR;
using Microsoft.Extensions.Options;

namespace BookStore.Api.Storefront;

/// Serves the storefront's pages: the same React app everywhere, plus the title,
/// description and preview image of the page being opened.
public static class StorefrontPages
{
    /// First path segment of every page in web/src/app/routes.tsx, and its title if
    /// search engines may list it. Anything else is a real 404.
    private static readonly Dictionary<string, (string Ar, string En, string Tr)?> StaticPages = new(StringComparer.Ordinal)
    {
        ["search"] = ("المكتبة", "Library", "Kütüphane"),
        ["paths"] = ("مسارات القراءة", "Reading paths", "Okuma yolları"),
        ["ask"] = ("اسأل أفندي", "Ask Efendi", "Efendi'ye sor"),
        ["legal"] = null, ["cart"] = null, ["checkout"] = null, ["track"] = null, ["returns"] = null,
        ["notify-me"] = null, ["account"] = null, ["login"] = null, ["register"] = null,
        ["forgot-password"] = null, ["reset-password"] = null, ["verify-email"] = null, ["admin"] = null
    };

    public static void MapStorefrontPages(this WebApplication app)
    {
        var options = app.Services.GetRequiredService<IOptions<StorefrontOptions>>().Value;
        if (string.IsNullOrWhiteSpace(options.IndexHtmlPath))
            return;

        // Read once at startup: a missing file stops a broken deployment right away.
        var indexHtml = File.ReadAllText(Path.Combine(app.Environment.ContentRootPath, options.IndexHtmlPath));
        var languages = options.LiveLanguages;

        app.MapFallback(async (HttpContext http, ISender sender, IOptions<StoreOptions> store) =>
        {
            // An unknown API address must stay a plain 404, not a web page.
            if (http.Request.Path.StartsWithSegments("/api") || http.Request.Path.StartsWithSegments("/uploads")
                || http.Request.Path.StartsWithSegments("/health"))
                return Results.NotFound();

            if (!HttpMethods.IsGet(http.Request.Method) && !HttpMethods.IsHead(http.Request.Method))
                return Results.StatusCode(StatusCodes.Status405MethodNotAllowed);

            var (language, path) = StorefrontPath.Split(http.Request.Path.Value);
            var meta = await ResolveAsync(
                new PageMetaFactory(store.Value, language), sender, language, path, http.Request.QueryString.HasValue,
                http.RequestAborted);

            // React sends visitors on a language that isn't live to the Arabic page.
            if (!languages.Contains(language))
                meta = meta with { CanonicalUrl = null };

            // The page names its script files by hash, which change on every release.
            http.Response.Headers.CacheControl = "no-cache";

            return Results.Content(
                StorefrontHtml.Render(indexHtml, meta, store.Value.NameIn(language)),
                "text/html; charset=utf-8",
                statusCode: meta.Exists ? StatusCodes.Status200OK : StatusCodes.Status404NotFound);
        }).ExcludeFromDescription();
    }

    private static async Task<PageMeta> ResolveAsync(
        PageMetaFactory factory, ISender sender, Language language, string path, bool hasQuery, CancellationToken ct)
    {
        var segments = path.Split('/', StringSplitOptions.RemoveEmptyEntries);

        switch (segments)
        {
            case []:
                return factory.Home();

            case ["books", var slug]:
                var book = await sender.Send(new GetPublicBookBySlugQuery(slug), ct);
                return book.IsSuccess ? factory.Book(book.Value) : factory.NotFound();

            case ["category", var slug]:
                var category = await sender.Send(new GetCategoryBySlugQuery(slug), ct);
                return category.IsSuccess ? factory.Category(category.Value) : factory.NotFound();

            case ["muhaqqiq", var slug]:
                var muhaqqiq = await sender.Send(new GetMuhaqqiqBySlugQuery(slug), ct);
                return muhaqqiq.IsSuccess ? factory.Muhaqqiq(muhaqqiq.Value) : factory.NotFound();

            case ["paths", var slug]:
                var readingPath = await sender.Send(new GetReadingPathBySlugQuery(slug, CustomerId: null), ct);
                return readingPath.IsSuccess ? factory.ReadingPath(readingPath.Value.Summary) : factory.NotFound();
        }

        if (!StaticPages.TryGetValue(segments[0], out var titles))
            return factory.NotFound();

        if (titles is not { } t)
            return factory.Static(path, title: null, indexable: false);

        var title = language switch { Language.En => t.En, Language.Tr => t.Tr, _ => t.Ar };

        // Filter and search combinations are endless: only the plain page is listed.
        return factory.Static("/" + segments[0], title, indexable: segments.Length == 1 && !hasQuery);
    }
}
