using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using RealEstate.Application.Common.Realtime;
using RealEstate.Application.Features.Chat;

namespace RealEstate.API.Realtime;

/// <summary>
/// Always connected while a user is signed in (one WebSocket per tab): account-wide events —
/// notifications, the chat unread badge with new-message alerts, session revocation. No client → server methods.
/// </summary>
[Authorize]
public sealed class NotificationHub(IPresenceService presence) : Hub
{
    public const string Path = "/hubs/notifications";

    public override Task OnConnectedAsync() =>
        presence.UserConnectedAsync(Context.RequireUserId(), Context.ConnectionId, Context.ConnectionAborted);

    public override Task OnDisconnectedAsync(Exception? exception) =>
        presence.UserDisconnectedAsync(Context.RequireUserId(), Context.ConnectionId, CancellationToken.None);
}

/// <summary>
/// Connected only while the messages page is open. Sending, receipts, typing and presence of the open conversation.
/// Errors reach the client as HubException with a JSON body {"code","message"} (see <see cref="RealtimeHubFilter"/>).
/// </summary>
[Authorize]
public sealed class ChatHub(IChatService chat, IPresenceService presence) : Hub
{
    public const string Path = "/hubs/chat";

    /// <summary>Per-connection state: conversations this connection joined (typing is only relayed for those).</summary>
    private const string JoinedKey = "chat:joined";

    public override Task OnConnectedAsync() =>
        presence.UserConnectedAsync(Context.RequireUserId(), Context.ConnectionId, Context.ConnectionAborted);

    public override Task OnDisconnectedAsync(Exception? exception) =>
        // Groups are dropped by SignalR automatically when the connection closes.
        presence.UserDisconnectedAsync(Context.RequireUserId(), Context.ConnectionId, CancellationToken.None);

    /// <summary>Sends a text message or a listing share. Returns the stored message (the ✓ acknowledgement).</summary>
    public Task<MessageDto> SendMessage(Guid conversationId, SendMessageRequest request) =>
        chat.SendAsync(Context.RequireUserId(), conversationId, request, Context.ConnectionAborted);

    /// <summary>The client received these messages (✓✓ for the sender).</summary>
    public Task MarkDelivered(Guid[] messageIds) =>
        chat.MarkDeliveredAsync(Context.RequireUserId(), messageIds ?? [], Context.ConnectionAborted);

    /// <summary>The user saw the conversation up to this message (null = everything).</summary>
    public Task MarkRead(Guid conversationId, Guid? upToMessageId) =>
        chat.MarkReadAsync(Context.RequireUserId(), conversationId, upToMessageId, Context.ConnectionAborted);

    /// <summary>The conversation is open on screen: typing indicator + the other user's presence. Returns their current presence.</summary>
    public async Task<PresenceDto> JoinConversation(Guid conversationId)
    {
        var userId = Context.RequireUserId();
        var (otherUserId, isBlocked) = await chat.GetCounterpartAsync(userId, conversationId, Context.ConnectionAborted);

        if (!isBlocked)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Conversation(conversationId), Context.ConnectionAborted);
            await Groups.AddToGroupAsync(Context.ConnectionId, RealtimeGroups.Presence(otherUserId), Context.ConnectionAborted);
            Joined[conversationId] = otherUserId;
        }
        // A blocked pair sees neither typing nor online status.
        return isBlocked
            ? new PresenceDto(otherUserId, false, null, true)
            : await presence.GetAsync(otherUserId, Context.ConnectionAborted);
    }

    public async Task LeaveConversation(Guid conversationId)
    {
        if (!Joined.Remove(conversationId, out var otherUserId)) return;
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeGroups.Conversation(conversationId), Context.ConnectionAborted);
        // Another open conversation with the same person may still need their presence.
        if (!Joined.ContainsValue(otherUserId))
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, RealtimeGroups.Presence(otherUserId), Context.ConnectionAborted);
    }

    /// <summary>Relayed to the conversation's other connections; the client throttles it (about every 3 s while typing).</summary>
    public Task Typing(Guid conversationId, bool isTyping)
    {
        if (!Joined.ContainsKey(conversationId)) return Task.CompletedTask;
        return Clients.OthersInGroup(RealtimeGroups.Conversation(conversationId)).SendAsync(
            RealtimeEvents.TypingChanged, new TypingDto(conversationId, Context.RequireUserId(), isTyping), Context.ConnectionAborted);
    }

    private Dictionary<Guid, Guid> Joined
    {
        get
        {
            if (Context.Items.TryGetValue(JoinedKey, out var value) && value is Dictionary<Guid, Guid> joined) return joined;
            var created = new Dictionary<Guid, Guid>();
            Context.Items[JoinedKey] = created;
            return created;
        }
    }
}

internal static class HubContextExtensions
{
    /// <summary>Hubs are [Authorize]d and <see cref="HubUserIdProvider"/> maps the "sub" claim, so this is always set.</summary>
    public static Guid RequireUserId(this HubCallerContext context) =>
        Guid.TryParse(context.UserIdentifier, out var id) ? id : throw new HubException("Unauthorized");
}
