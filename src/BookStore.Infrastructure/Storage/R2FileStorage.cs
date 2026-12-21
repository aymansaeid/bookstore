using System.Net;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using BookStore.Application.Abstractions.Storage;
using Microsoft.Extensions.Options;

namespace BookStore.Infrastructure.Storage;

public enum FileStorageProvider
{
    Local = 0,
    R2 = 1
}

public sealed class R2StorageOptions
{
    public const string SectionName = "R2";

    public string AccountId { get; init; } = string.Empty;
    public string Bucket { get; init; } = string.Empty;

    /// Secrets: environment variables or user-secrets, never appsettings.json.
    public string AccessKeyId { get; init; } = string.Empty;
    public string SecretAccessKey { get; init; } = string.Empty;

    /// The bucket's own domain, e.g. "https://cdn.example.com". No trailing slash.
    public string PublicBaseUrl { get; init; } = string.Empty;

    /// Only for buckets with a jurisdiction (…eu.r2.cloudflarestorage.com) or a
    /// local S3 server in tests. Empty: the account's normal address.
    public string ServiceUrl { get; init; } = string.Empty;

    public string Endpoint =>
        string.IsNullOrWhiteSpace(ServiceUrl) ? $"https://{AccountId}.r2.cloudflarestorage.com" : ServiceUrl;

    public bool IsComplete =>
        (!string.IsNullOrWhiteSpace(AccountId) || !string.IsNullOrWhiteSpace(ServiceUrl))
        && !string.IsNullOrWhiteSpace(Bucket)
        && !string.IsNullOrWhiteSpace(AccessKeyId)
        && !string.IsNullOrWhiteSpace(SecretAccessKey)
        && Uri.TryCreate(PublicBaseUrl, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps;
}

/// Cloudflare R2 through its S3-compatible API. Browsers load the images from
/// PublicBaseUrl (Cloudflare's network), so they never touch our server.
public sealed class R2FileStorage : IFileStorage, IDisposable
{
    /// File names are random and never reused: a changed image gets a new address,
    /// so browsers and Cloudflare may keep each one for a year.
    private const string Immutable = "public, max-age=31536000, immutable";

    private readonly AmazonS3Client _client;
    private readonly R2StorageOptions _options;

    public R2FileStorage(IOptions<R2StorageOptions> options)
    {
        _options = options.Value;
        _client = new AmazonS3Client(
            new BasicAWSCredentials(_options.AccessKeyId, _options.SecretAccessKey),
            new AmazonS3Config
            {
                ServiceURL = _options.Endpoint,
                AuthenticationRegion = "auto",
                ForcePathStyle = true,

                // The SDK's newer default checksums use an upload format R2 rejects.
                RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
                ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED
            });
    }

    public async Task<StoredFile> SaveAsync(
        Stream content, string contentType, string folder, CancellationToken ct = default)
    {
        var storageKey = StorageKeys.New(folder, ImageValidation.ExtensionFor(contentType));
        var size = content.Length - content.Position;

        await PutAsync(storageKey, content, contentType, ct);
        return new StoredFile(storageKey, size, contentType);
    }

    public Task SaveWithKeyAsync(string storageKey, Stream content, CancellationToken ct = default) =>
        PutAsync(storageKey, content, ContentTypeOf(storageKey), ct);

    /// Deleting a file that's already gone succeeds, like on local disk.
    public async Task DeleteAsync(string storageKey, CancellationToken ct = default)
    {
        StorageKeys.EnsureSafe(storageKey);
        await _client.DeleteObjectAsync(_options.Bucket, storageKey, ct);
    }

    public string GetPublicUrl(string storageKey) => $"{_options.PublicBaseUrl.TrimEnd('/')}/{storageKey}";

    public async Task<Stream?> OpenReadAsync(string storageKey, CancellationToken ct = default)
    {
        StorageKeys.EnsureSafe(storageKey);

        try
        {
            using var response = await _client.GetObjectAsync(_options.Bucket, storageKey, ct);

            // Copied, because image processing needs to rewind; files are at most a few MB.
            var buffer = new MemoryStream();
            await response.ResponseStream.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            return buffer;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public void Dispose() => _client.Dispose();

    private async Task PutAsync(string storageKey, Stream content, string contentType, CancellationToken ct)
    {
        StorageKeys.EnsureSafe(storageKey);

        var request = new PutObjectRequest
        {
            BucketName = _options.Bucket,
            Key = storageKey,
            InputStream = content,
            AutoCloseStream = false, // the caller owns it
            ContentType = contentType,

            // R2 doesn't support signed streaming uploads; HTTPS protects the content.
            UseChunkEncoding = false,
            DisablePayloadSigning = _options.Endpoint.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
        };
        request.Headers.CacheControl = Immutable;

        await _client.PutObjectAsync(request, ct);
    }

    private static string ContentTypeOf(string storageKey) => Path.GetExtension(storageKey) switch
    {
        ".webp" => "image/webp",
        ".jpg" => "image/jpeg",
        ".png" => "image/png",
        _ => "application/octet-stream"
    };
}
