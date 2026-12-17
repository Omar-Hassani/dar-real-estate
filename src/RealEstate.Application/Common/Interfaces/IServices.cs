using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Common.Interfaces;

/// <summary>The authenticated caller of the current request (null values for anonymous / background jobs).</summary>
public interface ICurrentUserService
{
    Guid? UserId { get; }
    bool IsAuthenticated { get; }
    IReadOnlyCollection<string> Roles { get; }
    bool IsInRole(string role);
    string? IpAddress { get; }
    string? UserAgent { get; }
}

// ---------- Auth ----------

public sealed record AccessTokenResult(string Token, DateTime ExpiresAt);
public sealed record RefreshTokenResult(string Token, DateTime ExpiresAt);

public interface IJwtTokenService
{
    AccessTokenResult CreateAccessToken(ApplicationUser user, IEnumerable<string> roles);

    /// <summary>Short-lived token proving the caller verified <paramref name="phoneNumber"/> by OTP for <paramref name="purpose"/>.</summary>
    string CreateVerificationToken(string phoneNumber, OtpPurpose purpose);

    /// <summary>Returns the verified phone number, or null when the token is invalid/expired/for another purpose.</summary>
    string? ValidateVerificationToken(string token, OtpPurpose purpose);
}

public interface IRefreshTokenService
{
    Task<RefreshTokenResult> IssueAsync(Guid userId, CancellationToken ct);

    /// <summary>Rotation: revokes the presented token and issues a new one. Reusing a revoked token revokes the whole session family.</summary>
    Task<(Guid UserId, RefreshTokenResult Token)> RotateAsync(string refreshToken, CancellationToken ct);

    Task RevokeAsync(string refreshToken, CancellationToken ct);
    Task RevokeAllAsync(Guid userId, CancellationToken ct);
}

public sealed record OtpSendResult(int ExpiresInSeconds, int ResendAfterSeconds);

public interface IOtpService
{
    Task<OtpSendResult> SendAsync(string phoneNumber, OtpPurpose purpose, OtpChannel channel, CancellationToken ct);
    /// <summary>True when the code is valid; consumes it. Throws when the attempt limit is exceeded.</summary>
    Task<bool> VerifyAsync(string phoneNumber, string code, OtpPurpose purpose, CancellationToken ct);
}

// ---------- Messaging ----------

public interface ISmsSender
{
    Task SendAsync(string phoneNumber, string message, OtpChannel channel, CancellationToken ct);
}

public interface IEmailSender
{
    Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct);
}

// ---------- Files & images ----------

/// <summary>Framework-agnostic uploaded file (the API maps IFormFile to this).</summary>
public sealed record FileUpload(Stream Content, string FileName, string ContentType, long Length);

public enum StorageVisibility { Public, Private }

public interface IFileStorage
{
    /// <summary>Saves the stream and returns the public URL (or the key for private files).</summary>
    Task<string> SaveAsync(string key, Stream content, string contentType, StorageVisibility visibility, CancellationToken ct);
    Task<Stream?> OpenReadAsync(string key, StorageVisibility visibility, CancellationToken ct);
    Task DeleteAsync(string key, StorageVisibility visibility, CancellationToken ct);
    string GetPublicUrl(string key);
}

/// <summary>
/// Short-lived tokens for private files that must load in an &lt;img&gt; (which cannot send the JWT header).
/// A token is issued only to users allowed to see the resource and is bound to that exact resource key.
/// </summary>
public interface IPrivateUrlSigner
{
    string CreateToken(string resource, TimeSpan lifetime);
    bool Validate(string resource, string? token);
}

public sealed record ProcessedImage(byte[] Main, byte[] Medium, byte[] Thumbnail, int Width, int Height, long PerceptualHash);

public interface IImageProcessor
{
    /// <summary>Validates, auto-orients, strips metadata (EXIF/GPS), resizes, encodes WebP, creates a thumbnail and a 64-bit dHash.</summary>
    Task<ProcessedImage> ProcessListingImageAsync(Stream input, CancellationToken ct);
    /// <summary>Square crop for avatars / logos.</summary>
    Task<byte[]> ProcessSquareImageAsync(Stream input, int size, CancellationToken ct);
}

/// <summary>Thrown by IImageProcessor for corrupt / unsupported / oversized images.</summary>
public sealed class InvalidImageException(string reason) : Exception(reason);

// ---------- Maps ----------

public sealed record GeocodingResult(string? DisplayAddress, string? Road, string? Suburb, string? City);

public interface IGeocodingService
{
    Task<GeocodingResult?> ReverseAsync(double latitude, double longitude, string language, CancellationToken ct);
}

// ---------- Exchange rates ----------

public sealed record RateSnapshot(decimal Buy, decimal Sell, decimal Mid, DateTime EffectiveFrom, string? Source, bool IsManual);

public interface IExchangeRateService
{
    /// <summary>Latest parallel-market mid rate: NEW SYP per 1 USD.</summary>
    Task<decimal?> GetUsdToSypRateAsync(CancellationToken ct = default);
    Task<decimal> ToUsdAsync(decimal amount, int currencyId, CancellationToken ct = default);
    Task<decimal?> ToUsdAsync(decimal? amount, string currencyCode, CancellationToken ct = default);
    Task<(RateSnapshot? Parallel, RateSnapshot? Official)> GetCurrentAsync(CancellationToken ct = default);
    void InvalidateCache();
}

public interface IExchangeRateSynchronizer
{
    /// <summary>Fetches from the providers now. Returns true when a new rate was stored.</summary>
    Task<bool> SyncOnceAsync(CancellationToken ct);
}

// ---------- Counters ----------

public interface IViewCounter
{
    /// <summary>Counts a view once per viewer per hour; written to the DB in batches.</summary>
    void RegisterView(Guid listingId, string viewerKey);
}

// ---------- AI (contracts only in this phase) ----------

public sealed record FraudAnalysis(decimal RiskScore, FraudRiskLevel RiskLevel, FraudDecision Decision, string SignalsJson, Guid? DuplicateOfListingId, string ModelVersion);

public interface IFraudDetector
{
    /// <summary>Null when detection is disabled.</summary>
    Task<FraudAnalysis?> AnalyzeAsync(Guid listingId, CancellationToken ct);
}

public sealed record PriceEstimation(decimal EstimatedPrice, decimal? Low, decimal? High, PriceIndicator Indicator, decimal DeviationPercent, decimal Confidence, int Comparables, string ModelVersion);

public interface IPriceEstimator
{
    Task<PriceEstimation?> EstimateAsync(Guid listingId, CancellationToken ct);
}
