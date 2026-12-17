using Microsoft.AspNetCore.SignalR;
using RealEstate.Application.Common.Realtime;
using RealEstate.Application.Features.Chat;

namespace RealEstate.API.Realtime;

/// <summary>
/// <see cref="IRealtimeNotifier"/> over SignalR. User-addressed sends reach every connection of the user on every instance
/// (with the Redis backplane). Errors are logged and swallowed: realtime is best effort, clients resync on reconnect.
/// </summary>
public sealed class SignalRRealtimeNotifier(
    IHubContext<ChatHub> chat,
    IHubContext<NotificationHub> notifications,
    ILogger<SignalRRealtimeNotifier> logger) : IRealtimeNotifier
{
    // ---- ChatHub ----

    public Task MessageReceivedAsync(Guid userId, MessageDto message, CancellationToken ct = default) =>
        ToChatUser(userId, RealtimeEvents.MessageReceived, message, ct);

    public Task MessagesDeliveredAsync(Guid userId, MessagesDeliveredDto payload, CancellationToken ct = default) =>
        ToChatUser(userId, RealtimeEvents.MessagesDelivered, payload, ct);

    public Task MessagesReadAsync(Guid userId, MessagesReadDto payload, CancellationToken ct = default) =>
        ToChatUser(userId, RealtimeEvents.MessagesRead, payload, ct);

    public Task ConversationUpdatedAsync(Guid userId, ConversationListItemDto conversation, CancellationToken ct = default) =>
        ToChatUser(userId, RealtimeEvents.ConversationUpdated, conversation, ct);

    public Task ConversationRemovedAsync(Guid userId, Guid conversationId, CancellationToken ct = default) =>
        ToChatUser(userId, RealtimeEvents.ConversationRemoved, new { conversationId }, ct);

    public Task PresenceChangedAsync(PresenceDto presence, CancellationToken ct = default) =>
        SafeAsync(RealtimeEvents.PresenceChanged, presence.UserId,
            () => chat.Clients.Group(RealtimeGroups.Presence(presence.UserId)).SendAsync(RealtimeEvents.PresenceChanged, presence, ct));

    // ---- NotificationHub ----

    public Task ChatUnreadCountChangedAsync(Guid userId, ChatUnreadDto unread, CancellationToken ct = default) =>
        SendToUserAsync(userId, RealtimeEvents.ChatUnreadCountChanged, unread, ct);

    public Task SendToUserAsync(Guid userId, string eventName, object payload, CancellationToken ct = default) =>
        SafeAsync(eventName, userId, () => notifications.Clients.User(userId.ToString()).SendAsync(eventName, payload, ct));

    public Task SessionRevokedAsync(Guid userId, CancellationToken ct = default) =>
        SafeAsync(RealtimeEvents.SessionRevoked, userId,
            () => notifications.Clients.User(userId.ToString()).SendAsync(RealtimeEvents.SessionRevoked, ct));

    private Task ToChatUser(Guid userId, string eventName, object payload, CancellationToken ct) =>
        SafeAsync(eventName, userId, () => chat.Clients.User(userId.ToString()).SendAsync(eventName, payload, ct));

    private async Task SafeAsync(string eventName, Guid userId, Func<Task> send)
    {
        try
        {
            await send();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Realtime event {Event} to {UserId} failed", eventName, userId);
        }
    }
}
