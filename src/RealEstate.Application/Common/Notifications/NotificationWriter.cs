using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Realtime;
using RealEstate.Application.Features.Notifications;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Common.Notifications;

/// <summary>
/// Adds a notification to the caller's unit of work (atomic with the business change, e.g. approving a listing).
/// Nothing leaves the server until the caller's SaveChangesAsync succeeds: then the in-app event is broadcast and
/// push / email / SMS are scheduled (see <see cref="INotificationDispatcher"/>).
/// </summary>
public interface INotificationWriter
{
    Task AddAsync(NotificationMessage message, CancellationToken ct);
}

internal sealed class NotificationWriter(
    IApplicationDbContext db,
    IBilingualTextProvider texts,
    NotificationOutbox outbox) : INotificationWriter
{
    public async Task AddAsync(NotificationMessage message, CancellationToken ct)
    {
        Notification? existing = null;
        if (message.GroupKey is { } key)
        {
            // Unsaved one in this unit of work first, then the stored unread one.
            existing = db.Notifications.Local.FirstOrDefault(n => n.UserId == message.UserId && n.GroupKey == key && !n.IsRead && !n.IsDeleted)
                       ?? await db.Notifications.FirstOrDefaultAsync(n => n.UserId == message.UserId && n.GroupKey == key && !n.IsRead, ct);
        }

        var count = (existing?.Count ?? 0) + 1;
        var grouped = count > 1;
        var title = grouped && message.GroupedTitleKey is { } gt ? texts.Get(gt, [count, .. message.TitleArgs]) : texts.Get(message.TitleKey, message.TitleArgs);
        var body = grouped && message.GroupedBodyKey is { } gb ? texts.Get(gb, [count, .. message.BodyArgs]) : texts.Get(message.BodyKey, message.BodyArgs);

        var notification = existing ?? new Notification { UserId = message.UserId, Type = message.Type, GroupKey = message.GroupKey };
        notification.TitleAr = title.Ar;
        notification.TitleEn = title.En;
        notification.BodyAr = body.Ar;
        notification.BodyEn = body.En;
        notification.LinkPath = message.LinkPath;
        notification.DataJson = message.Data is null ? null : JsonSerializer.Serialize(message.Data, JsonSerializerOptions.Web);
        notification.Count = count;

        // A merge only modifies the row: the audit interceptor sets UpdatedAt (CreatedAt is locked on updates),
        // and UpdatedAt ?? CreatedAt is the "latest event" time the lists sort and display by.
        if (existing is null) db.Notifications.Add(notification);

        outbox.Add(notification, DeliveryOptions.From(message, isMerge: existing is not null));
    }
}

/// <summary>Notifications added in the current scope that are waiting for a successful save (scoped).</summary>
public sealed class NotificationOutbox
{
    private readonly List<(Notification Notification, DeliveryOptions Options)> _pending = [];

    public bool IsEmpty => _pending.Count == 0;

    public void Add(Notification notification, DeliveryOptions options)
    {
        _pending.RemoveAll(p => ReferenceEquals(p.Notification, notification));
        _pending.Add((notification, options));
    }

    /// <summary>Removes and returns the entries the predicate says were persisted.</summary>
    public IReadOnlyList<(Notification Notification, DeliveryOptions Options)> TakePersisted(Func<Notification, bool> isPersisted)
    {
        var saved = _pending.Where(p => isPersisted(p.Notification)).ToList();
        _pending.RemoveAll(p => saved.Contains(p));
        return saved;
    }

    public void Clear() => _pending.Clear();
}

/// <summary>Runs after a successful save: broadcast in-app, schedule the external channels.</summary>
public interface INotificationDispatcher
{
    Task DispatchAsync(IReadOnlyList<(Notification Notification, DeliveryOptions Options)> saved, CancellationToken ct);
}

internal sealed class NotificationDispatcher(
    IApplicationDbContext db,
    IRealtimeNotifier realtime,
    INotificationJobScheduler scheduler,
    ILogger<NotificationDispatcher> logger) : INotificationDispatcher
{
    public async Task DispatchAsync(IReadOnlyList<(Notification Notification, DeliveryOptions Options)> saved, CancellationToken ct)
    {
        if (saved.Count == 0) return;

        var userIds = saved.Select(s => s.Notification.UserId).Distinct().ToList();
        var arabicUsers = (await db.Users.AsNoTracking()
                .Where(u => userIds.Contains(u.Id) && u.PreferredLanguage == Language.Arabic)
                .Select(u => u.Id).ToListAsync(ct))
            .ToHashSet();

        foreach (var (notification, options) in saved)
        {
            try
            {
                await realtime.SendToUserAsync(notification.UserId, RealtimeEvents.NotificationReceived,
                    NotificationMapping.ToDto(notification, arabicUsers.Contains(notification.UserId)), ct);
                scheduler.EnqueuePlan(notification.Id, options);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The notification is stored; a lost broadcast / schedule must not fail the business operation.
                logger.LogError(ex, "Dispatching notification {NotificationId} failed", notification.Id);
            }
        }

        foreach (var userId in userIds)
        {
            var unread = await db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct);
            await realtime.SendToUserAsync(userId, RealtimeEvents.NotificationUnreadCountChanged, new NotificationUnreadDto(unread), ct);
        }
    }
}

public static class NotificationMapping
{
    public static NotificationDto ToDto(Notification n, bool arabic) => new()
    {
        Id = n.Id,
        Type = n.Type,
        Title = arabic ? n.TitleAr : n.TitleEn,
        Body = arabic ? n.BodyAr : n.BodyEn,
        LinkPath = n.LinkPath,
        Data = ParseData(n.DataJson),
        Count = n.Count,
        IsRead = n.IsRead,
        // Latest event: a merged notification ("3 new messages") shows the time of its newest message.
        CreatedAt = n.UpdatedAt ?? n.CreatedAt
    };

    public static JsonElement? ParseData(string? json)
    {
        if (string.IsNullOrEmpty(json)) return null;
        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
