# Production settings

Everything here is configuration. Set secrets as environment variables on the server,
never in `appsettings.json` (`:` becomes `__`, so `R2:Bucket` is `R2__Bucket`).

## Before the first Release build

| What | Why |
| --- | --- |
| `SIXLABORS_LICENSE_KEY` or `sixlabors.lic` | ImageSharp 4 refuses to build in Release without a key. Free Community key under USD 1M revenue: https://sixlabors.com/pricing |
| MediatR key | Runs without one, but production use requires it. Free Community key: https://mediatr.io |
| `Jwt__SigningKey`, `CustomerJwt__SigningKey` | The values in `appsettings.json` are public. Generate new ones: `openssl rand -base64 48` (one each) |
| `Payments__Provider=None` | Bank transfer and cash on delivery only. The app refuses to start in production with `Mock` |

## 1. Visitor IP behind Docker

Give the Docker network a fixed range and trust exactly that range:

```yaml
networks:
  web:
    ipam:
      config: [{ subnet: 172.30.0.0/24 }]
```

```
ReverseProxy__KnownNetworks__0=172.30.0.0/24
```

The server must be reachable **only through Cloudflare** (a tunnel, or a firewall that allows
only Cloudflare's addresses). Otherwise a visitor can connect directly and invent an IP.

If the setting is missing, the log says so once: `CF-Connecting-IP arrived from …, which is not
a trusted proxy`.

## 2. Search

`dotnet ef database update` creates the full-text index. SQL Server needs its Full-Text
component (Linux: the `mssql-server-fts` package; the plain Docker image doesn't include it).
Without it the site works, but search is slow and the log warns.

Installed Full-Text after running the migration? Run this once:

```sql
CREATE FULLTEXT CATALOG [BookStoreCatalog];
CREATE FULLTEXT INDEX ON [dbo].[Books] ([SearchText] LANGUAGE 0)
    KEY INDEX [PK_Books] ON [BookStoreCatalog]
    WITH (CHANGE_TRACKING = AUTO, STOPLIST = OFF);
```

Filter counts are cached for 5 minutes and result pages for 1 minute. Admin edits clear both at
once. The cache lives in one process: with two API servers, an edit shows on the other after at
most those times.

## 3. Pages, sitemap and robots.txt

```
Store__StorefrontBaseUrl=https://your-domain
Storefront__IndexHtmlPath=/app/web/index.html   # the built web/dist/index.html
Storefront__Languages__0=ar                     # same list as the web build's VITE_LANGUAGES
```

The web server serves the files in `web/dist` that exist (`/assets/*`, icons) and sends
**everything else** to the API. The API answers `/robots.txt`, `/sitemap.xml` and every page.
Caddy example:

```
handle /assets/* {
    root * /srv/web
    header Cache-Control "public, max-age=31536000, immutable"
    file_server
}
@icons path /favicon.svg /favicon-32.png /apple-touch-icon.png
handle @icons {
    root * /srv/web
    file_server
}
handle {
    reverse_proxy api:8080
}
```

A new storefront route needs its first path segment added to `StaticPages` in
`StorefrontPages.cs`, or it answers 404 to search engines.

After launch, add the domain in Google Search Console and submit `/sitemap.xml`.

## 4. Images on Cloudflare R2

In Cloudflare: create a bucket, connect a custom domain to it (for example `cdn.your-domain`),
and create an R2 API token with *Object Read & Write* on that bucket only.

```
FileStorage__Provider=R2
R2__AccountId=…
R2__Bucket=…
R2__AccessKeyId=…
R2__SecretAccessKey=…
R2__PublicBaseUrl=https://cdn.your-domain
```

Images uploaded before the switch: copy them once. File names stay the same, so the database
needs no change.

```
rclone copy src/BookStore.Api/wwwroot/uploads r2:YOUR_BUCKET --header-upload "Cache-Control: public, max-age=31536000, immutable"
```
