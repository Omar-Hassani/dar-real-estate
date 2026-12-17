using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Notifications;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Common.Realtime;

namespace RealEstate.Application.Features.Notifications;

/// <summary>The bell: send a standalone notification, list, read, delete.</summary>
public interface INotificationService
{
    /// <summary>
    /// Stores and dispatches a notification on its own (own scope and save), for events that are not part of a larger
    /// business transaction (chat, background jobs). Never throws: a failed notification must not fail the caller.
    /// </summary>
    Task NotifyAsync(NotificationMessage message, CancellationToken ct);

    Task<PagedResult<NotificationDto>> GetAsync(Guid userId, NotificationListQuery query, CancellationToken ct);
    Task<NotificationUnreadDto> GetUnreadCountAsync(Guid userId, CancellationToken ct);
    Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct);
    Task MarkAllReadAsync(Guid userId, CancellationToken ct);
    Task DeleteAsync(Guid userId, Guid notificationId, CancellationToken ct);
    /// <summary>E.g. "conversation:{id}" once the conversation is read.</summary>
    Task MarkGroupReadAsync(Guid userId, string groupKey, CancellationToken ct);
}

public sealed class NotificationService(
    IApplicationDbContext db,
    IServiceScopeFactory scopes,
    IRealtimeNotifier realtime,
    TimeProvider clock,
    ILogger<NotificationService> logger) : INotificationService
{
    public async Task NotifyAsync(NotificationMessage message, CancellationToken ct)
    {
        // Two attempts: concurrent merges of the same group can collide on the unique "unread per group" index;
        // the second attempt then finds the row the other request created and merges into it.
        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var writer = scope.ServiceProvider.GetRequiredService<INotificationWriter>();
                var scopedDb = scope.ServiceProvider.GetRequiredService<IApplicationDbContext>();
                await writer.AddAsync(message, ct);
                await scopedDb.SaveChangesAsync(ct);
                return;
            }
            catch (DbUpdateException ex) when (attempt == 1)
            {
                logger.LogDebug(ex, "Notification merge conflict for {GroupKey}; retrying", message.GroupKey);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Could not store notification {Type} for {UserId}", message.Type, message.UserId);
                return;
            }
        }
    }

    public async Task<PagedResult<NotificationDto>> GetAsync(Guid userId, NotificationListQuery query, CancellationToken ct)
    {
        var q = db.Notifications.AsNoTracking().Where(n => n.UserId == userId);
        if (query.Type is { } type) q = q.Where(n => n.Type == type);
        if (query.UnreadOnly) q = q.Where(n => !n.IsRead);

        // Newest event first (a merge refreshes UpdatedAt; reading uses ExecuteUpdate, which does not touch it).
        var page = await q.OrderByDescending(n => n.UpdatedAt ?? n.CreatedAt).ToPagedResultAsync(query, ct);
        var arabic = Lang.IsArabic;
        return page.Map(n => NotificationMapping.ToDto(n, arabic));
    }

    public async Task<NotificationUnreadDto> GetUnreadCountAsync(Guid userId, CancellationToken ct) =>
        new(await db.Notifications.CountAsync(n => n.UserId == userId && !n.IsRead, ct));

    public async Task MarkReadAsync(Guid userId, Guid notificationId, CancellationToken ct)
    {
        var now = Now();
        var updated = await db.Notifications
            .Where(n => n.Id == notificationId && n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAt, now), ct);
        if (updated == 0 && !await db.Notifications.AnyAsync(n => n.Id == notificationId && n.UserId == userId, ct))
            throw new NotFoundException("Entity.Notification", notificationId);
        if (updated > 0) await PublishUnreadAsync(userId, ct);
    }

    public async Task MarkAllReadAsync(Guid userId, CancellationToken ct)
    {
        var now = Now();
        var updated = await db.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAt, now), ct);
        if (updated > 0) await PublishUnreadAsync(userId, ct);
    }

    public async Task DeleteAsync(Guid userId, Guid notificationId, CancellationToken ct)
    {
        var notification = await db.Notifications.FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId, ct)
                           ?? throw new NotFoundException("Entity.Notification", notificationId);
        var wasUnread = !notification.IsRead;
        db.Notifications.Remove(notification); // soft delete (interceptor)
        await db.SaveChangesAsync(ct);
        if (wasUnread) await PublishUnreadAsync(userId, ct);
    }

    public async Task MarkGroupReadAsync(Guid userId, string groupKey, CancellationToken ct)
    {
        var now = Now();
        var updated = await db.Notifications
            .Where(n => n.UserId == userId && n.GroupKey == groupKey && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true).SetProperty(n => n.ReadAt, now), ct);
        if (updated > 0) await PublishUnreadAsync(userId, ct);
    }

    private async Task PublishUnreadAsync(Guid userId, CancellationToken ct) =>
        await realtime.SendToUserAsync(userId, RealtimeEvents.NotificationUnreadCountChanged, await GetUnreadCountAsync(userId, ct), ct);

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;
}
