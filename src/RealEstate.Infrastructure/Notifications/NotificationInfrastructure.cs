using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RealEstate.Application.Common.Notifications;
using RealEstate.Application.Features.Notifications;

namespace RealEstate.Infrastructure.Notifications;

/// <summary>
/// After a successful SaveChanges, hands the notifications that were actually persisted to the dispatcher
/// (broadcast + schedule). A failed save dispatches nothing; its notifications stay pending for a later successful save.
/// The dispatcher is resolved lazily: it depends on the DbContext, which depends on this interceptor.
/// </summary>
internal sealed class NotificationDispatchInterceptor(IServiceProvider services, ILogger<NotificationDispatchInterceptor> logger)
    : SaveChangesInterceptor
{
    public override async ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken ct = default)
    {
        await DispatchAsync(eventData.Context, ct);
        return result;
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        DispatchAsync(eventData.Context, CancellationToken.None).GetAwaiter().GetResult();
        return result;
    }

    private async Task DispatchAsync(DbContext? context, CancellationToken ct)
    {
        if (context is null) return;
        var outbox = services.GetService<NotificationOutbox>();
        if (outbox is null || outbox.IsEmpty) return;

        var saved = outbox.TakePersisted(n => context.Entry(n).State == EntityState.Unchanged);
        if (saved.Count == 0) return;

        try
        {
            await services.GetRequiredService<INotificationDispatcher>().DispatchAsync(saved, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The business change is committed; never turn it into an error because of a notification.
            logger.LogError(ex, "Notification dispatch failed after save");
        }
    }
}

/// <summary>DEVELOPMENT ONLY until Web Push (VAPID) is wired in: logs the push instead of sending it.</summary>
internal sealed class LoggingWebPushSender(ILogger<LoggingWebPushSender> logger) : IWebPushSender
{
    public Task<PushSendResult> SendAsync(string endpoint, string p256dh, string auth, PushPayload payload, CancellationToken ct)
    {
        logger.LogWarning("[DEV PUSH] {Endpoint} | {Title} | {Body} | {Url} | tag={Tag}",
            endpoint.Length > 60 ? endpoint[..60] + "…" : endpoint, payload.Title, payload.Body, payload.Url, payload.Tag);
        return Task.FromResult(PushSendResult.Sent);
    }
}
