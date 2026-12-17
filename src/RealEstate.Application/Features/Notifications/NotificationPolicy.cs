using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Notifications;

/// <summary>
/// What to notify. Texts are resource keys rendered in both languages when stored; an argument that differs per
/// language is passed as <see cref="Common.Localization.BilingualText"/>.
/// </summary>
public sealed record NotificationMessage(Guid UserId, NotificationType Type, string TitleKey, string BodyKey)
{
    public object[] TitleArgs { get; init; } = [];
    public object[] BodyArgs { get; init; } = [];
    /// <summary>Page to open, without the language prefix (e.g. "/dashboard/listings").</summary>
    public string? LinkPath { get; init; }
    /// <summary>Extra deep-link data (serialized to JSON).</summary>
    public object? Data { get; init; }

    /// <summary>Unread notifications with the same key are merged into one (Count grows).</summary>
    public string? GroupKey { get; init; }
    /// <summary>Texts once merged (Count &gt; 1). Argument {0} is the count, followed by TitleArgs / BodyArgs.</summary>
    public string? GroupedTitleKey { get; init; }
    public string? GroupedBodyKey { get; init; }

    /// <summary>Channels this event must not use (e.g. the saved-search email goes out in the digest instead).</summary>
    public NotificationChannel[] ExcludedChannels { get; init; } = [];
    /// <summary>Push only when the user has no open tab (chat: an open tab already shows the message).</summary>
    public bool PushOnlyWhenOffline { get; init; }
    /// <summary>High-priority delivery queue (chat).</summary>
    public bool Critical { get; init; }
}

/// <summary>Delivery instructions that travel with the background jobs (serializable).</summary>
public sealed record DeliveryOptions(NotificationChannel[] ExcludedChannels, bool PushOnlyWhenOffline, bool IsMerge, bool Critical)
{
    public static DeliveryOptions From(NotificationMessage m, bool isMerge) =>
        new(m.ExcludedChannels, m.PushOnlyWhenOffline, isMerge, m.Critical);
}

/// <summary>
/// The default type × channel matrix (approved design). Only the user's differences are stored (NotificationPreferences),
/// so defaults can change without a data migration. In-app is always on: it is the notification itself.
/// </summary>
public static class NotificationMatrix
{
    public static readonly NotificationChannel[] ExternalChannels = [NotificationChannel.Push, NotificationChannel.Email, NotificationChannel.Sms];

    // Types listed in the settings page, in display order, with their default external channels.
    private static readonly (NotificationType Type, NotificationChannel[] Defaults)[] Rows =
    [
        (NotificationType.NewMessage, [NotificationChannel.Push]),
        (NotificationType.ListingApproved, [NotificationChannel.Push, NotificationChannel.Email]),
        (NotificationType.ListingRejected, [NotificationChannel.Push, NotificationChannel.Email, NotificationChannel.Sms]),
        (NotificationType.SavedSearchMatch, [NotificationChannel.Push, NotificationChannel.Email]),
        (NotificationType.PriceDrop, [NotificationChannel.Push]),
        (NotificationType.ListingExpiringSoon, [NotificationChannel.Push, NotificationChannel.Email]),
        (NotificationType.ListingExpired, [NotificationChannel.Push, NotificationChannel.Email]),
        (NotificationType.VerificationUpdate, [NotificationChannel.Push, NotificationChannel.Email, NotificationChannel.Sms]),
        (NotificationType.NewReview, [NotificationChannel.Push]),
        (NotificationType.ReportUpdate, [NotificationChannel.Email]),
    ];

    public static IReadOnlyList<NotificationType> ConfigurableTypes { get; } = Rows.Select(r => r.Type).ToArray();

    public static bool IsConfigurable(NotificationType type) => Rows.Any(r => r.Type == type);

    /// <summary>Default for a channel. Types outside the matrix (system, payments, digest) are in-app only by default.</summary>
    public static bool IsEnabledByDefault(NotificationType type, NotificationChannel channel)
    {
        if (channel == NotificationChannel.InApp) return true;
        foreach (var row in Rows)
            if (row.Type == type) return row.Defaults.Contains(channel);
        return false;
    }

    public static bool IsEnabled(NotificationType type, NotificationChannel channel,
        IReadOnlyDictionary<(NotificationType, NotificationChannel), bool> overrides) =>
        channel == NotificationChannel.InApp ||
        (overrides.TryGetValue((type, channel), out var enabled) ? enabled : IsEnabledByDefault(type, channel));
}

/// <summary>Quiet hours in the user's own time zone. The window may cross midnight (22:00 → 07:00).</summary>
public sealed record QuietHours(bool Enabled, TimeOnly? Start, TimeOnly? End, string TimeZone)
{
    public static readonly QuietHours Off = new(false, null, null, DefaultTimeZone);
    public const string DefaultTimeZone = "Asia/Damascus";

    /// <summary>When the current quiet period ends (UTC), or null when <paramref name="utcNow"/> is not inside one.</summary>
    public DateTime? EndOfQuietPeriod(DateTime utcNow)
    {
        if (!Enabled || Start is not { } start || End is not { } end || start == end) return null;

        var zone = ResolveZone(TimeZone);
        var local = TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utcNow, DateTimeKind.Utc), zone);
        var now = TimeOnly.FromDateTime(local);

        bool inside;
        DateTime endLocalDate;
        if (start < end)
        {
            // Same-day window, e.g. 13:00 → 16:00.
            inside = now >= start && now < end;
            endLocalDate = local.Date;
        }
        else
        {
            // Crosses midnight, e.g. 22:00 → 07:00.
            inside = now >= start || now < end;
            endLocalDate = now >= start ? local.Date.AddDays(1) : local.Date;
        }
        if (!inside) return null;

        var endLocal = DateTime.SpecifyKind(endLocalDate.Add(end.ToTimeSpan()), DateTimeKind.Unspecified);
        // A DST gap at the end time: move forward one hour rather than throw.
        if (zone.IsInvalidTime(endLocal)) endLocal = endLocal.AddHours(1);
        return TimeZoneInfo.ConvertTimeToUtc(endLocal, zone);
    }

    public static bool IsValidTimeZone(string? id) => Common.Localization.TimeZones.IsValid(id);

    private static TimeZoneInfo ResolveZone(string id) => Common.Localization.TimeZones.Resolve(id);
}

public enum DeliveryAction { Send, Skip, Delay }

/// <summary>Outcome for one channel. <see cref="Reason"/> is stored in NotificationDeliveries for support ("why no email?").</summary>
public sealed record DeliveryDecision(DeliveryAction Action, string? Reason = null, DateTime? NotBefore = null)
{
    public static readonly DeliveryDecision Send = new(DeliveryAction.Send);
    public static DeliveryDecision Skip(string reason) => new(DeliveryAction.Skip, reason);
    public static DeliveryDecision Delay(DateTime until) => new(DeliveryAction.Delay, "quiet-hours", until);
}

/// <summary>Everything the policy needs about the recipient (loaded once per notification).</summary>
public sealed record RecipientProfile(
    bool HasEmail,
    bool HasPhone,
    bool HasPushSubscription,
    bool IsActive,
    QuietHours QuietHours,
    IReadOnlyDictionary<(NotificationType, NotificationChannel), bool> Overrides);

/// <summary>
/// Pure decision: should this notification go out on this channel now, later, or not at all.
/// No I/O, so the whole rule set is unit-tested directly.
/// </summary>
public static class DeliveryPolicy
{
    public static DeliveryDecision Decide(NotificationType type, NotificationChannel channel, DeliveryOptions options,
        RecipientProfile recipient, DateTime utcNow)
    {
        if (channel == NotificationChannel.InApp) return DeliveryDecision.Skip("in-app-is-immediate");
        if (options.ExcludedChannels.Contains(channel)) return DeliveryDecision.Skip("excluded");
        if (!recipient.IsActive) return DeliveryDecision.Skip("inactive-account");
        if (!NotificationMatrix.IsEnabled(type, channel, recipient.Overrides)) return DeliveryDecision.Skip("disabled-by-user");

        // A merged (grouped) event refreshes the push notification only; no second email / SMS for the same group.
        if (options.IsMerge && channel != NotificationChannel.Push) return DeliveryDecision.Skip("merged");

        switch (channel)
        {
            case NotificationChannel.Push when !recipient.HasPushSubscription: return DeliveryDecision.Skip("no-push-subscription");
            case NotificationChannel.Email when !recipient.HasEmail: return DeliveryDecision.Skip("no-email");
            case NotificationChannel.Sms when !recipient.HasPhone: return DeliveryDecision.Skip("no-phone");
        }

        if (recipient.QuietHours.EndOfQuietPeriod(utcNow) is { } quietEnd)
        {
            // Chat push is dropped, not delayed: the messages are waiting in the inbox anyway.
            if (type == NotificationType.NewMessage) return DeliveryDecision.Skip("quiet-hours");
            return DeliveryDecision.Delay(quietEnd);
        }

        return DeliveryDecision.Send;
    }
}
