using System.ComponentModel.DataAnnotations;

namespace RealEstate.Infrastructure.Options;

/// <summary>Section "Jwt". SigningKey comes from user-secrets / environment, never from appsettings.json.</summary>
public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    [Required] public string Issuer { get; set; } = "RealEstate.API";
    [Required] public string Audience { get; set; } = "RealEstate.Client";
    /// <summary>HMAC-SHA256 key, at least 32 characters.</summary>
    [Required, MinLength(32)] public string SigningKey { get; set; } = default!;
    [Range(1, 120)] public int AccessTokenMinutes { get; set; } = 15;
    [Range(1, 365)] public int RefreshTokenDays { get; set; } = 30;
    [Range(1, 60)] public int VerificationTokenMinutes { get; set; } = 15;
}

/// <summary>Section "Otp".</summary>
public sealed class OtpOptions
{
    public const string SectionName = "Otp";

    [Range(4, 8)] public int CodeLength { get; set; } = 6;
    [Range(1, 30)] public int ExpiryMinutes { get; set; } = 5;
    [Range(10, 600)] public int ResendCooldownSeconds { get; set; } = 60;
    [Range(1, 50)] public int MaxPerPhonePerHour { get; set; } = 5;
    [Range(1, 20)] public int MaxAttempts { get; set; } = 5;
}

public enum StorageProvider { Local, S3 }

/// <summary>Section "Storage".</summary>
public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public StorageProvider Provider { get; set; } = StorageProvider.Local;
    /// <summary>Base URL that public keys are appended to (CDN in production).</summary>
    /// <remarks>Relative ("/uploads") = same origin through the web proxy; absolute CDN URL in production.</remarks>
    [Required] public string PublicBaseUrl { get; set; } = "/uploads";
    public LocalStorageOptions Local { get; set; } = new();
    public S3StorageOptions S3 { get; set; } = new();
}

public sealed class LocalStorageOptions
{
    /// <summary>Served as static files at /uploads.</summary>
    public string PublicRootPath { get; set; } = "wwwroot/uploads";
    /// <summary>NOT served (verification documents).</summary>
    public string PrivateRootPath { get; set; } = "App_Data/private";
}

/// <summary>Any S3-compatible service (AWS S3, Cloudflare R2, MinIO, Wasabi).</summary>
public sealed class S3StorageOptions
{
    public string? ServiceUrl { get; set; }
    public string? Region { get; set; }
    public string PublicBucket { get; set; } = "realestate-public";
    public string PrivateBucket { get; set; } = "realestate-private";
    public string? AccessKey { get; set; }
    public string? SecretKey { get; set; }
}

public enum MessagingProvider { Logging, Smtp }

/// <summary>Section "Sms". "Logging" prints messages (and OTP codes) to the log — development only.</summary>
public sealed class SmsOptions
{
    public const string SectionName = "Sms";
    public string Provider { get; set; } = "Logging";
    public string? ApiUrl { get; set; }
    public string? ApiKey { get; set; }
    public string? SenderId { get; set; }
}

/// <summary>Section "Email".</summary>
public sealed class EmailOptions
{
    public const string SectionName = "Email";
    public MessagingProvider Provider { get; set; } = MessagingProvider.Logging;
    public string? Host { get; set; }
    public int Port { get; set; } = 587;
    public bool UseStartTls { get; set; } = true;
    public string? Username { get; set; }
    public string? Password { get; set; }
    public string FromAddress { get; set; } = "no-reply@example.com";
    public string FromName { get; set; } = "RealEstate";
    /// <summary>Logging provider only: folder where each email is saved as .html (development preview).</summary>
    public string? DevOutputDirectory { get; set; }
}

/// <summary>Section "Maps". Nominatim (OpenStreetMap) requires an identifying User-Agent.</summary>
public sealed class MapsOptions
{
    public const string SectionName = "Maps";
    public string NominatimBaseUrl { get; set; } = "https://nominatim.openstreetmap.org/";
    public string UserAgent { get; set; } = "RealEstatePlatform/1.0";
    public int TimeoutSeconds { get; set; } = 10;
}

/// <summary>Section "Ai". Disabled in this phase (null implementations are registered).</summary>
public sealed class AiOptions
{
    public const string SectionName = "Ai";
    public bool PriceEstimationEnabled { get; set; }
    public bool FraudDetectionEnabled { get; set; }
    public string? Endpoint { get; set; }
    public string? ApiKey { get; set; }
}

/// <summary>Section "Seed": first admin account, created at startup if no admin exists.</summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";
    public string? AdminPhone { get; set; }
    public string? AdminEmail { get; set; }
    public string? AdminPassword { get; set; }
    public string AdminFullName { get; set; } = "System Admin";
}
