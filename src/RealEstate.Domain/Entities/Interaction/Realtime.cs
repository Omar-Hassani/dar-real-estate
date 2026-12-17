using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Entities.Interaction;

/// <summary>
/// A user blocked another user: no messages either way, in any conversation.
/// Unblocking deletes the row (no soft delete: there is nothing to keep).
/// </summary>
public class UserBlock : IAuditLogIgnored
{
    public Guid BlockerId { get; set; }
    public ApplicationUser Blocker { get; set; } = default!;
    public Guid BlockedId { get; set; }
    public ApplicationUser Blocked { get; set; } = default!;
    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// One override of the default notification matrix (type × channel). Only what the user changed is stored;
/// the defaults live in code so they can evolve without a data migration.
/// </summary>
public class NotificationPreference : IAuditLogIgnored
{
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = default!;
    public NotificationType Type { get; set; }
    public NotificationChannel Channel { get; set; }
    public bool Enabled { get; set; }
}

/// <summary>Per-user notification settings (1:1 with the user, created on first change).</summary>
public class UserNotificationSettings : IAuditLogIgnored
{
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = default!;

    /// <summary>Push / email / SMS wait until the quiet period ends (in-app notifications are always stored).</summary>
    public bool QuietHoursEnabled { get; set; }
    public TimeOnly? QuietHoursStart { get; set; }
    public TimeOnly? QuietHoursEnd { get; set; }
    /// <summary>IANA time zone of the quiet hours (Syrians abroad live in other zones).</summary>
    public string TimeZone { get; set; } = "Asia/Damascus";

    /// <summary>Play a sound for new chat messages while the site is open.</summary>
    public bool SoundEnabled { get; set; } = true;
    public bool WeeklyDigestEnabled { get; set; }
    public DateTime UpdatedAt { get; set; }
}

/// <summary>A browser / device subscribed to Web Push (VAPID). Removed when the push service says it expired.</summary>
public class PushSubscription : IAuditLogIgnored
{
    public Guid Id { get; set; }
    public Guid UserId { get; set; }
    public ApplicationUser User { get; set; } = default!;

    public string Endpoint { get; set; } = default!;
    public string P256dh { get; set; } = default!;
    public string Auth { get; set; } = default!;
    public string? UserAgent { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    /// <summary>Consecutive failures (not "gone"); the subscription is dropped after a few.</summary>
    public int FailureCount { get; set; }
}

/// <summary>Delivery log of a notification on one channel (retries, errors, "why didn't I get the email").</summary>
public class NotificationDelivery : IAuditLogIgnored
{
    public long Id { get; set; }
    public Guid NotificationId { get; set; }
    public Notification Notification { get; set; } = default!;

    public NotificationChannel Channel { get; set; }
    public NotificationDeliveryStatus Status { get; set; } = NotificationDeliveryStatus.Pending;
    public int Attempts { get; set; }
    public string? LastError { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? SentAt { get; set; }
}
