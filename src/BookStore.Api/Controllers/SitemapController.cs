using System.Text;
using BookStore.Api.Storefront;
using BookStore.Application.Abstractions.Queries;
using BookStore.Application.Common;
using BookStore.Application.Seo;
using BookStore.Domain.Common;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace BookStore.Api.Controllers;

/// What search engines read first. Always current: built from the database.
[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class SitemapController(
    ISitemapQueries queries, IOptions<StoreOptions> store, IOptions<StorefrontOptions> storefront) : ControllerBase
{
    /// No Disallow for cart, checkout or account: those pages say "noindex", and a
    /// crawler has to be allowed in to read that. /api must stay open too, because
    /// Google runs the page's JavaScript.
    [HttpGet("/robots.txt")]
    public IActionResult Robots() => Cached(
        $"User-agent: *\nDisallow: /admin\nDisallow: /api/admin\n\nSitemap: {Absolute("/sitemap.xml")}\n", "text/plain");

    [HttpGet("/sitemap.xml")]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var bookFiles = (await queries.CountBooksAsync(ct) + SitemapXml.BooksPerFile - 1) / SitemapXml.BooksPerFile;

        var files = Enumerable.Range(1, bookFiles).Select(n => $"/sitemaps/books-{n}.xml").Prepend("/sitemaps/pages.xml");
        return Cached(SitemapXml.Index(files.Select(Absolute)), "application/xml");
    }

    [HttpGet("/sitemaps/pages.xml")]
    public async Task<IActionResult> Pages(CancellationToken ct)
    {
        var paths = new List<string> { "/", "/search", "/paths", "/ask" };
        paths.AddRange(Under("category", await queries.ListCategorySlugsAsync(ct)));
        paths.AddRange(Under("muhaqqiq", await queries.ListMuhaqqiqSlugsAsync(ct)));
        paths.AddRange(Under("paths", await queries.ListReadingPathSlugsAsync(ct)));

        return Urls(paths);
    }

    [HttpGet("/sitemaps/books-{number:int:min(1):max(5000)}.xml")]
    public async Task<IActionResult> Books(int number, CancellationToken ct)
    {
        var slugs = await queries.ListBookSlugsAsync((number - 1) * SitemapXml.BooksPerFile, SitemapXml.BooksPerFile, ct);
        return slugs.Count == 0 ? NotFound() : Urls(Under("books", slugs));
    }

    private static IEnumerable<string> Under(string section, IEnumerable<string> slugs) =>
        slugs.Select(slug => $"/{section}/{Uri.EscapeDataString(slug)}");

    private IActionResult Urls(IEnumerable<string> paths) =>
        Cached(SitemapXml.Urls(store.Value, storefront.Value.LiveLanguages, paths), "application/xml");

    private string Absolute(string path) => StorefrontLinks.For(store.Value, Languages.Default, path);

    private ContentResult Cached(string content, string contentType)
    {
        Response.Headers.CacheControl = "public, max-age=3600";
        return Content(content, contentType, Encoding.UTF8);
    }
}
