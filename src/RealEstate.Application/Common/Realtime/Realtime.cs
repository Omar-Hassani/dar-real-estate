using RealEstate.Application.Features.Chat;

namespace RealEstate.Application.Common.Realtime;

/// <summary>Names of the server → client events (the Angular client subscribes to the same strings).</summary>
public static class RealtimeEvents
{
    // ChatHub (/hubs/chat) — only while the messages page is open.
    public const string MessageReceived = "MessageReceived";
    public const string MessagesDelivered = "MessagesDelivered";
    public const string MessagesRead = "MessagesRead";
    public const string TypingChanged = "TypingChanged";
    public const string PresenceChanged = "PresenceChanged";
    public const string ConversationUpdated = "ConversationUpdated";
    public const string ConversationRemoved = "ConversationRemoved";

    // NotificationHub (/hubs/notifications) — always connected for signed-in users.
    public const string NotificationReceived = "NotificationReceived";
    public const string NotificationUnreadCountChanged = "NotificationUnreadCountChanged";
    public const string ChatUnreadCountChanged = "ChatUnreadCountChanged";
    public const string SessionRevoked = "SessionRevoked";
}

/// <summary>SignalR group names.</summary>
public static class RealtimeGroups
{
    /// <summary>Connections that opened the conversation (typing indicator).</summary>
    public static string Conversation(Guid conversationId) => $"conv:{conversationId:N}";
    /// <summary>Connections watching a user's online status.</summary>
    public static string Presence(Guid userId) => $"presence:{userId:N}";
}

/// <summary>
/// Pushes events to users' live connections (every device and tab). Implemented over SignalR in the API;
/// application services call it after their changes are saved. Failures are logged, never thrown to the caller.
/// </summary>
public interface IRealtimeNotifier
{
    // ---- chat (ChatHub) ----
    Task MessageReceivedAsync(Guid userId, MessageDto message, CancellationToken ct = default);
    Task MessagesDeliveredAsync(Guid userId, MessagesDeliveredDto payload, CancellationToken ct = default);
    Task MessagesReadAsync(Guid userId, MessagesReadDto payload, CancellationToken ct = default);
    Task ConversationUpdatedAsync(Guid userId, ConversationListItemDto conversation, CancellationToken ct = default);
    Task ConversationRemovedAsync(Guid userId, Guid conversationId, CancellationToken ct = default);
    /// <summary>To everyone watching <paramref name="presence"/>.UserId (group presence:{userId}).</summary>
    Task PresenceChangedAsync(PresenceDto presence, CancellationToken ct = default);

    // ---- account-wide (NotificationHub) ----
    Task ChatUnreadCountChangedAsync(Guid userId, ChatUnreadDto unread, CancellationToken ct = default);
    /// <summary>Generic NotificationHub event (the notification feature defines its payloads).</summary>
    Task SendToUserAsync(Guid userId, string eventName, object payload, CancellationToken ct = default);
    /// <summary>Sessions were revoked (ban, sign out everywhere, password reset): clients re-validate their refresh token.</summary>
    Task SessionRevokedAsync(Guid userId, CancellationToken ct = default);
}

/// <summary>
/// Live connections per user across both hubs. In memory for one instance, Redis when SignalR:Redis is configured.
/// </summary>
public interface IPresenceTracker
{
    /// <summary>Registers a connection; true when it is the user's first live connection (just came online).</summary>
    Task<bool> ConnectedAsync(Guid userId, string connectionId);
    /// <summary>Removes a connection; true when it was the user's last one (just went offline).</summary>
    Task<bool> DisconnectedAsync(Guid userId, string connectionId);
    Task<bool> IsOnlineAsync(Guid userId);
}
