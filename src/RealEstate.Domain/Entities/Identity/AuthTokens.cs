using RealEstate.Domain.Common;
using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Entities.Identity;

/// <summary>
/// Security tokens do NOT inherit BaseEntity: they are short-lived, never edited or soft-deleted,
/// and are purged physically by a cleanup job.
/// </summary>
public class RefreshToken : IAuditLogIgnored
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = default!;

    /// <summary>SHA-256 of the token. The raw token is only ever sent to the client.</summary>
    public string TokenHash { get; set; } = default!;
    public DateTime ExpiresAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByIp { get; set; }
    public string? DeviceInfo { get; set; }

    public DateTime? RevokedAt { get; set; }
    public string? RevokedByIp { get; set; }
    public string? ReplacedByTokenHash { get; set; }

    public bool IsActive => RevokedAt is null && DateTime.UtcNow < ExpiresAt;
}

public class OtpCode : IAuditLogIgnored
{
    public Guid Id { get; set; }

    /// <summary>E.164 phone. OTP can exist before the user does (registration).</summary>
    public string PhoneNumber { get; set; } = default!;
    public Guid? UserId { get; set; }
    public ApplicationUser? User { get; set; }

    /// <summary>Hash of the code — never store the plain code.</summary>
    public string CodeHash { get; set; } = default!;
    public OtpPurpose Purpose { get; set; }
    public OtpChannel Channel { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime ExpiresAt { get; set; }
    public DateTime? ConsumedAt { get; set; }
    public byte AttemptCount { get; set; }
    public string? IpAddress { get; set; }
}
