using BookStore.Domain.Common;

namespace BookStore.Api.Storefront;

public sealed class StorefrontOptions
{
    public const string SectionName = "Storefront";

    /// The built web/dist/index.html. Empty (development): Vite serves the pages
    /// and the API answers only /api, the sitemap and robots.txt.
    public string IndexHtmlPath { get; init; } = string.Empty;

    /// Languages live on the storefront. Keep equal to the web build's VITE_LANGUAGES.
    public string[] Languages { get; init; } = ["ar"];

    /// Arabic first: it's always on, and the default for search engines.
    public IReadOnlyList<Language> LiveLanguages =>
        Languages.Where(code => Domain.Common.Languages.TryParse(code, out _))
            .Select(code => Domain.Common.Languages.ParseOrDefault(code))
            .Append(Language.Ar)
            .Distinct()
            .Order()
            .ToList();
}
