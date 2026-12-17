using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Infrastructure.Options;

namespace RealEstate.Infrastructure.Storage;

/// <summary>Development storage on the local disk. Public files are served by UseStaticFiles at /uploads.</summary>
public sealed class LocalFileStorage(IOptions<StorageOptions> options, IWebHostEnvironment env) : IFileStorage
{
    private readonly StorageOptions _o = options.Value;

    public async Task<string> SaveAsync(string key, Stream content, string contentType, StorageVisibility visibility, CancellationToken ct)
    {
        var path = PathFor(key, visibility);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await using (var file = File.Create(path))
            await content.CopyToAsync(file, ct);
        return visibility == StorageVisibility.Public ? GetPublicUrl(key) : key;
    }

    public Task<Stream?> OpenReadAsync(string key, StorageVisibility visibility, CancellationToken ct)
    {
        var path = PathFor(key, visibility);
        return Task.FromResult<Stream?>(File.Exists(path) ? File.OpenRead(path) : null);
    }

    public Task DeleteAsync(string key, StorageVisibility visibility, CancellationToken ct)
    {
        var path = PathFor(key, visibility);
        if (File.Exists(path)) File.Delete(path);
        return Task.CompletedTask;
    }

    public string GetPublicUrl(string key) => $"{_o.PublicBaseUrl.TrimEnd('/')}/{key}";

    /// <summary>Resolves the key under the root and refuses path traversal ("../").</summary>
    private string PathFor(string key, StorageVisibility visibility)
    {
        var root = Path.GetFullPath(Path.Combine(env.ContentRootPath,
            visibility == StorageVisibility.Public ? _o.Local.PublicRootPath : _o.Local.PrivateRootPath));
        var full = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Invalid storage key.");
        return full;
    }
}

/// <summary>Production storage on any S3-compatible service (AWS S3, Cloudflare R2, MinIO...).</summary>
public sealed class S3FileStorage(IAmazonS3 s3, IOptions<StorageOptions> options) : IFileStorage
{
    private readonly StorageOptions _o = options.Value;

    public async Task<string> SaveAsync(string key, Stream content, string contentType, StorageVisibility visibility, CancellationToken ct)
    {
        await s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = Bucket(visibility),
            Key = key,
            InputStream = content,
            ContentType = contentType,
            Headers = { CacheControl = visibility == StorageVisibility.Public ? "public, max-age=31536000, immutable" : "private, no-store" },
            DisablePayloadSigning = true // required by Cloudflare R2
        }, ct);
        return visibility == StorageVisibility.Public ? GetPublicUrl(key) : key;
    }

    public async Task<Stream?> OpenReadAsync(string key, StorageVisibility visibility, CancellationToken ct)
    {
        try
        {
            var response = await s3.GetObjectAsync(Bucket(visibility), key, ct);
            var buffer = new MemoryStream();
            await response.ResponseStream.CopyToAsync(buffer, ct);
            buffer.Position = 0;
            return buffer;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public Task DeleteAsync(string key, StorageVisibility visibility, CancellationToken ct) =>
        s3.DeleteObjectAsync(Bucket(visibility), key, ct);

    public string GetPublicUrl(string key) => $"{_o.PublicBaseUrl.TrimEnd('/')}/{key}";

    private string Bucket(StorageVisibility v) => v == StorageVisibility.Public ? _o.S3.PublicBucket : _o.S3.PrivateBucket;
}
