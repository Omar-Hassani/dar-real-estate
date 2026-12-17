using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Entities.Auditing;

/// <summary>
/// Generic append-only audit trail written by the SaveChanges interceptor.
/// long IDENTITY key (never exposed, very high volume, insert-only) and no BaseEntity (never updated or deleted).
/// No FK to Users on purpose: audit rows must survive anything and must not slow down writes.
/// </summary>
public class AuditLog
{
    public long Id { get; set; }
    public Guid? UserId { get; set; }
    public AuditAction Action { get; set; }
    public string EntityName { get; set; } = default!;
    public string EntityId { get; set; } = default!;
    /// <summary>JSON of changed properties before / after.</summary>
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public string? ChangedColumns { get; set; }
    public string? IpAddress { get; set; }
    public string? UserAgent { get; set; }
    public DateTime Timestamp { get; set; }
}
