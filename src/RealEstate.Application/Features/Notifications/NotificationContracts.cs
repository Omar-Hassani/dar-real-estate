using System.Text.Json;
using FluentValidation;
using RealEstate.Application.Common.Pagination;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Notifications;

// ---------- Read models ----------

public sealed class NotificationDto
{
    public Guid Id { get; init; }
    public NotificationType Type { get; init; }
    public string Title { get; init; } = default!;
    public string? Body { get; init; }
    /// <summary>Without the language prefix; the client adds /ar or /en.</summary>
    public string? LinkPath { get; init; }
    public JsonElement? Data { get; init; }
    /// <summary>Events merged into this item ("3 new messages").</summary>
    public int Count { get; init; }
    public bool IsRead { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed record NotificationUnreadDto(int Count);

public sealed record ChannelSettingDto(NotificationChannel Channel, bool Enabled, bool EnabledByDefault, bool Locked);

public sealed record NotificationTypeSettingDto(NotificationType Type, IReadOnlyList<ChannelSettingDto> Channels);

public sealed class NotificationSettingsDto
{
    public IReadOnlyList<NotificationTypeSettingDto> Types { get; init; } = [];
    public bool QuietHoursEnabled { get; init; }
    /// <summary>"HH:mm" in <see cref="TimeZone"/>.</summary>
    public string? QuietHoursStart { get; init; }
    public string? QuietHoursEnd { get; init; }
    public string TimeZone { get; init; } = QuietHours.DefaultTimeZone;
    public bool SoundEnabled { get; init; }
    public bool WeeklyDigestEnabled { get; init; }
    /// <summary>What the user can receive at all (no email address → the email column is informative only).</summary>
    public bool HasEmail { get; init; }
    public bool HasPhone { get; init; }
    public int PushDevices { get; init; }
}

// ---------- Requests ----------

public sealed class NotificationListQuery : PaginationParams
{
    public NotificationType? Type { get; set; }
    public bool UnreadOnly { get; set; }
}

public sealed record PreferenceUpdate(NotificationType Type, NotificationChannel Channel, bool Enabled);

public sealed record UpdateNotificationSettingsRequest(
    IReadOnlyList<PreferenceUpdate>? Preferences,
    bool QuietHoursEnabled,
    string? QuietHoursStart,
    string? QuietHoursEnd,
    string? TimeZone,
    bool SoundEnabled,
    bool WeeklyDigestEnabled);

public sealed class UpdateNotificationSettingsRequestValidator : AbstractValidator<UpdateNotificationSettingsRequest>
{
    public UpdateNotificationSettingsRequestValidator()
    {
        RuleFor(x => x.QuietHoursStart).NotEmpty().Must(BeTime).When(x => x.QuietHoursEnabled);
        RuleFor(x => x.QuietHoursEnd).NotEmpty().Must(BeTime).When(x => x.QuietHoursEnabled);
        RuleFor(x => x.TimeZone).Must(QuietHours.IsValidTimeZone).When(x => !string.IsNullOrEmpty(x.TimeZone));
        RuleForEach(x => x.Preferences).ChildRules(p =>
        {
            p.RuleFor(x => x.Type).Must(NotificationMatrix.IsConfigurable);
            p.RuleFor(x => x.Channel).IsInEnum().NotEqual(NotificationChannel.InApp);
        });
        RuleFor(x => x.Preferences).Must(p => p is null || p.Count <= 100);
    }

    public static bool BeTime(string? value) => TryParseTime(value, out _);

    public static bool TryParseTime(string? value, out TimeOnly time) =>
        TimeOnly.TryParseExact(value ?? string.Empty, ["HH:mm", "H:mm", "HH:mm:ss"], System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out time);
}

// ---------- Ports (implemented in Infrastructure / API) ----------

/// <summary>
/// Background execution of notification deliveries. In-process until Hangfire replaces it (queues "notifications" /
/// "critical", retries with backoff). Jobs carry only ids and <see cref="DeliveryOptions"/>: they reload everything.
/// </summary>
public interface INotificationJobScheduler
{
    /// <summary>Decide the external channels of a stored notification and schedule them.</summary>
    void EnqueuePlan(Guid notificationId, DeliveryOptions options);
    /// <summary>Deliver on one channel, now or at <paramref name="notBefore"/> (end of quiet hours).</summary>
    void EnqueueDelivery(Guid notificationId, NotificationChannel channel, DeliveryOptions options, DateTime? notBefore);
}

public enum PushSendResult { Sent, Gone, Failed }

/// <summary>Payload shown by the service worker. <see cref="Tag"/> replaces an older notification with the same tag.</summary>
public sealed record PushPayload(string Title, string? Body, string Url, string? Tag, string Lang);

/// <summary>Web Push (VAPID) to one subscription.</summary>
public interface IWebPushSender
{
    Task<PushSendResult> SendAsync(string endpoint, string p256dh, string auth, PushPayload payload, CancellationToken ct);
}
