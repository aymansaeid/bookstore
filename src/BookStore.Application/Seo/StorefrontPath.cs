using BookStore.Domain.Common;

namespace BookStore.Application.Seo;

/// "/en/books/x" → English, "/books/x". The storefront's splitLanguage() in C#.
public static class StorefrontPath
{
    public static (Language Language, string Path) Split(string? path)
    {
        path = string.IsNullOrEmpty(path) ? "/" : path;

        foreach (var language in Languages.Translatable)
        {
            var prefix = language.UrlPrefix();
            if (path == prefix)
                return (language, "/");
            if (path.StartsWith(prefix + "/", StringComparison.Ordinal))
                return (language, path[prefix.Length..]);
        }

        return (Languages.Default, path);
    }
}
