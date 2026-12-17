using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Common.Realtime;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Notifications;

/// <summary>Background side of notifications: decide the channels, then deliver one channel per job (own retries).</summary>
public interface INotificationDeliveryService
{
    Task PlanAsync(Guid notificationId, DeliveryOptions options, CancellationToken ct);
    /// <summary>Throws on a transient failure so the scheduler retries (the attempt is recorded first).</summary>
    Task DeliverAsync(Guid notificationId, NotificationChannel channel, DeliveryOptions options, CancellationToken ct);
}

public sealed class NotificationDeliveryService(
    IApplicationDbContext db,
    INotificationJobScheduler scheduler,
    IPresenceTracker presence,
    IWebPushSender push,
    IEmailSender email,
    ISmsSender sms,
    INotificationEmailRenderer emailRenderer,
    IBilingualTextProvider texts,
    IOptions<SiteOptions> site,
    TimeProvider clock,
    ILogger<NotificationDeliveryService> logger) : INotificationDeliveryService
{
    public const string SettingsPath = "/dashboard/notifications/settings";
    public const string InboxPath = "/dashboard/notifications";
    private const int MaxErrorLength = 1000;
    private const int MaxSmsLength = 320;
    private const int MaxPushFailures = 5;

    public async Task PlanAsync(Guid notificationId, DeliveryOptions options, CancellationToken ct)
    {
        var notification = await db.Notifications.AsNoTracking()
            .Where(n => n.Id == notificationId)
            .Select(n => new { n.Id, n.UserId, n.Type })
            .FirstOrDefaultAsync(ct);
        if (notification is null) return; // deleted meanwhile

        var recipient = await LoadRecipientAsync(notification.UserId, ct);
        if (recipient is null) return;

        var now = Now();
        var deliveries = await db.NotificationDeliveries.Where(d => d.NotificationId == notificationId).ToListAsync(ct);
        var toEnqueue = new List<(NotificationChannel Channel, DateTime? NotBefore)>();

        foreach (var channel in NotificationMatrix.ExternalChannels)
        {
            var decision = DeliveryPolicy.Decide(notification.Type, channel, options, recipient.Profile, now);
            // Excluded channels belong to another flow (e.g. the digest email): nothing to log for this notification.
            if (decision is { Action: DeliveryAction.Skip, Reason: "excluded" }) continue;

            var row = deliveries.FirstOrDefault(d => d.Channel == channel);
            if (row is null)
            {
                row = new NotificationDelivery { NotificationId = notificationId, Channel = channel, CreatedAt = now };
                db.NotificationDeliveries.Add(row);
            }
            else if (options.IsMerge && decision.Action == DeliveryAction.Skip)
            {
                // A merged event must not turn an earlier "sent" email row into a skipped one: keep existing rows as they are.
                continue;
            }
            else if (options.IsMerge && row.Status == NotificationDeliveryStatus.Pending)
            {
                // A delivery is already scheduled (e.g. until quiet hours end) and reads the notification when it runs,
                // so it sends the latest merged state: a second job would mean a second (re-alerting) push.
                continue;
            }
            else if (!options.IsMerge && row.Status == NotificationDeliveryStatus.Sent)
            {
                // The plan job ran again (at-least-once delivery, retry after a partial failure): never re-send.
                continue;
            }

            switch (decision.Action)
            {
                case DeliveryAction.Skip:
                    row.Status = NotificationDeliveryStatus.Skipped;
                    row.LastError = decision.Reason;
                    break;
                case DeliveryAction.Delay:
                    row.Status = NotificationDeliveryStatus.Pending;
                    row.LastError = $"{decision.Reason} until {decision.NotBefore:O}";
                    toEnqueue.Add((channel, decision.NotBefore));
                    break;
                default:
                    row.Status = NotificationDeliveryStatus.Pending;
                    row.LastError = null;
                    toEnqueue.Add((channel, null));
                    break;
            }
        }

        await db.SaveChangesAsync(ct);
        foreach (var (channel, notBefore) in toEnqueue)
            scheduler.EnqueueDelivery(notificationId, channel, options, notBefore);
    }

    public async Task DeliverAsync(Guid notificationId, NotificationChannel channel, DeliveryOptions options, CancellationToken ct)
    {
        var row = await db.NotificationDeliveries.FirstOrDefaultAsync(d => d.NotificationId == notificationId && d.Channel == channel, ct);
        if (row is null) return;
        if (row.Status == NotificationDeliveryStatus.Sent && !options.IsMerge) return; // re-run of a finished job

        var notification = await db.Notifications.AsNoTracking().FirstOrDefaultAsync(n => n.Id == notificationId, ct);
        if (notification is null)
        {
            await FinishAsync(row, NotificationDeliveryStatus.Skipped, "deleted", ct);
            return;
        }
        // Seen in the app before a delayed (quiet hours) or retried delivery ran: don't send it again elsewhere.
        if (notification.IsRead)
        {
            await FinishAsync(row, NotificationDeliveryStatus.Skipped, "already-read", ct);
            return;
        }

        var user = await db.Users.AsNoTracking().Where(u => u.Id == notification.UserId)
            .Select(u => new { u.FullName, u.Email, u.PhoneNumber, Arabic = u.PreferredLanguage == Language.Arabic })
            .FirstOrDefaultAsync(ct);
        if (user is null)
        {
            await FinishAsync(row, NotificationDeliveryStatus.Skipped, "no-user", ct);
            return;
        }

        var title = user.Arabic ? notification.TitleAr : notification.TitleEn;
        var body = user.Arabic ? notification.BodyAr : notification.BodyEn;
        var lang = user.Arabic ? Lang.Arabic : Lang.English;
        var url = SiteUrl(lang, notification.LinkPath ?? InboxPath);

        row.Attempts++;
        try
        {
            string? skipReason = channel switch
            {
                NotificationChannel.Push => await SendPushAsync(notification, options, title, body, url, lang, ct),
                NotificationChannel.Email => await SendEmailAsync(user.Email, user.FullName, user.Arabic, title, body, url, lang, ct),
                NotificationChannel.Sms => await SendSmsAsync(user.PhoneNumber, user.Arabic, title, body, ct),
                _ => "unsupported-channel"
            };

            if (skipReason is null) await FinishAsync(row, NotificationDeliveryStatus.Sent, null, ct);
            else await FinishAsync(row, NotificationDeliveryStatus.Skipped, skipReason, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Delivery of {NotificationId} via {Channel} failed (attempt {Attempt})", notificationId, channel, row.Attempts);
            await FinishAsync(row, NotificationDeliveryStatus.Failed, Truncate(ex.Message, MaxErrorLength), CancellationToken.None);
            throw; // the scheduler retries with backoff
        }
    }

    // ---------------- Channels (return a skip reason, or null when sent) ----------------

    private async Task<string?> SendPushAsync(Notification notification, DeliveryOptions options, string title, string? body,
        string url, string lang, CancellationToken ct)
    {
        if (options.PushOnlyWhenOffline && await presence.IsOnlineAsync(notification.UserId)) return "online";

        var subscriptions = await db.PushSubscriptions.Where(s => s.UserId == notification.UserId).ToListAsync(ct);
        if (subscriptions.Count == 0) return "no-push-subscription";

        var payload = new PushPayload(title, body, url, notification.GroupKey ?? notification.Id.ToString("N"), lang);
        int sent = 0, failed = 0;
        foreach (var subscription in subscriptions)
        {
            var result = await push.SendAsync(subscription.Endpoint, subscription.P256dh, subscription.Auth, payload, ct);
            switch (result)
            {
                case PushSendResult.Sent:
                    sent++;
                    subscription.LastUsedAt = Now();
                    subscription.FailureCount = 0;
                    break;
                case PushSendResult.Gone:
                    // Unsubscribed / expired in the browser: the push service says it will never work again.
                    db.PushSubscriptions.Remove(subscription);
                    break;
                default:
                    failed++;
                    if (++subscription.FailureCount >= MaxPushFailures) db.PushSubscriptions.Remove(subscription);
                    break;
            }
        }
        await db.SaveChangesAsync(ct);

        if (sent > 0) return null;
        if (failed > 0) throw new InvalidOperationException($"Push failed on {failed} device(s)");
        return "subscriptions-expired";
    }

    private async Task<string?> SendEmailAsync(string? to, string name, bool arabic, string title, string? body, string url,
        string lang, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(to)) return "no-email";
        var rendered = emailRenderer.Render(arabic, name, title, body, url, SiteUrl(lang, SettingsPath));
        await email.SendAsync(to, rendered.Subject, rendered.Html, ct);
        return null;
    }

    private async Task<string?> SendSmsAsync(string? phone, bool arabic, string title, string? body, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(phone)) return "no-phone";
        var text = Truncate(texts.Get(arabic, "Sms.Notification", title, body ?? string.Empty), MaxSmsLength);
        await sms.SendAsync(phone, text, OtpChannel.Sms, ct);
        return null;
    }

    // ---------------- Helpers ----------------

    private sealed record Recipient(RecipientProfile Profile);

    private async Task<Recipient?> LoadRecipientAsync(Guid userId, CancellationToken ct)
    {
        var nowOffset = clock.GetUtcNow();
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => new
            {
                HasEmail = u.Email != null,
                HasPhone = u.PhoneNumber != null && u.PhoneNumberConfirmed,
                IsActive = !u.IsDeleted && (u.LockoutEnd == null || u.LockoutEnd <= nowOffset)
            })
            .FirstOrDefaultAsync(ct);
        if (user is null) return null;

        var settings = await db.UserNotificationSettings.AsNoTracking().FirstOrDefaultAsync(s => s.UserId == userId, ct);
        var overrides = await db.NotificationPreferences.AsNoTracking().Where(p => p.UserId == userId)
            .ToDictionaryAsync(p => (p.Type, p.Channel), p => p.Enabled, ct);
        var hasPush = await db.PushSubscriptions.AnyAsync(s => s.UserId == userId, ct);

        var quiet = settings is null
            ? QuietHours.Off
            : new QuietHours(settings.QuietHoursEnabled, settings.QuietHoursStart, settings.QuietHoursEnd, settings.TimeZone);
        return new Recipient(new RecipientProfile(user.HasEmail, user.HasPhone, hasPush, user.IsActive, quiet, overrides));
    }

    private async Task FinishAsync(NotificationDelivery row, NotificationDeliveryStatus status, string? error, CancellationToken ct)
    {
        row.Status = status;
        row.LastError = error;
        if (status == NotificationDeliveryStatus.Sent) row.SentAt = Now();
        await db.SaveChangesAsync(ct);
    }

    private string SiteUrl(string lang, string path) =>
        $"{site.Value.PublicUrl.TrimEnd('/')}/{lang}{(path.StartsWith('/') ? path : "/" + path)}";

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}
