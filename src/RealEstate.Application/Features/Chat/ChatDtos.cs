using FluentValidation;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Chat;

// ---------- Read models ----------

/// <summary>The other participant as shown in the inbox / conversation header.</summary>
public sealed record ChatUserDto(Guid Id, string Name, string? AvatarUrl, bool IsVerified, string? AgencyName);

/// <summary>Listing the conversation is about, or a listing shared inside it.</summary>
public sealed record ChatListingDto(
    Guid Id, long ReferenceNumber, string Slug, string? Title, string? ThumbnailUrl,
    ListingStatus Status, PriceDto Price, string City);

/// <summary>✓ sent · ✓✓ delivered · ✓✓ (coloured) read — only meaningful for my own messages.</summary>
public enum MessageDeliveryState { Sent = 1, Delivered = 2, Read = 3 }

public sealed record LastMessageDto(Guid Id, Guid SenderId, MessageType Type, string? Preview, DateTime At, MessageDeliveryState State);

public sealed class ConversationListItemDto
{
    public Guid Id { get; init; }
    public ChatListingDto Listing { get; init; } = default!;
    public ChatUserDto OtherUser { get; init; } = default!;
    public LastMessageDto? LastMessage { get; init; }
    public int UnreadCount { get; init; }
    public bool IsArchived { get; init; }
    /// <summary>Either side blocked the other: no new messages.</summary>
    public bool IsBlocked { get; init; }
}

public sealed class ConversationDto
{
    public Guid Id { get; init; }
    public ChatListingDto Listing { get; init; } = default!;
    public ChatUserDto OtherUser { get; init; } = default!;
    /// <summary>True when I started the conversation (I am the interested party, not the listing owner).</summary>
    public bool IsInitiator { get; init; }
    public int UnreadCount { get; init; }
    public bool IsArchived { get; init; }
    public bool BlockedByMe { get; init; }
    /// <summary>False when either side blocked the other.</summary>
    public bool CanReply { get; init; }
    public DateTime CreatedAt { get; init; }
}

/// <summary>Image attachment. URLs are signed and expire (see Chat:AttachmentUrlLifetimeMinutes).</summary>
public sealed record ChatAttachmentDto(string Url, string? ThumbnailUrl, int? Width, int? Height);

public sealed class MessageDto
{
    public Guid Id { get; init; }
    public Guid ConversationId { get; init; }
    /// <summary>Echo of the sender's client id: the sender replaces its optimistic bubble with this message.</summary>
    public Guid ClientMessageId { get; init; }
    public Guid SenderId { get; init; }
    public MessageType Type { get; init; }
    public string? Body { get; init; }
    public ChatAttachmentDto? Attachment { get; init; }
    public ChatListingDto? SharedListing { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? DeliveredAt { get; init; }
    public DateTime? ReadAt { get; init; }
}

/// <summary>Inbox page; pass <see cref="NextCursor"/> back as ?cursor= for the next (older) page.</summary>
public sealed record CursorPage<T>(IReadOnlyList<T> Items, string? NextCursor);

/// <summary>Messages in chronological order (oldest first).</summary>
public sealed record MessagesPage(IReadOnlyList<MessageDto> Items, bool HasMoreBefore, bool HasMoreAfter);

/// <summary>A new message for the toast / sound shown outside the messages page.</summary>
public sealed record ChatAlertDto(Guid ConversationId, Guid MessageId, Guid SenderId, string SenderName, MessageType Type, string? Preview);

/// <summary>Badge on the messages icon: total unread messages and conversations with unread messages.</summary>
public sealed record ChatUnreadDto(int TotalUnread, int Conversations, ChatAlertDto? Alert = null);

/// <summary>Online / last seen. <see cref="Hidden"/> = the user turned the status off (nothing else is sent).</summary>
public sealed record PresenceDto(Guid UserId, bool IsOnline, DateTime? LastSeenAt, bool Hidden);

public sealed record TypingDto(Guid ConversationId, Guid UserId, bool IsTyping);

public sealed record MessagesDeliveredDto(Guid ConversationId, IReadOnlyList<Guid> MessageIds, DateTime DeliveredAt);

/// <summary>All my messages in the conversation sent at or before <see cref="UpTo"/> are now read.</summary>
public sealed record MessagesReadDto(Guid ConversationId, Guid ReaderId, DateTime UpTo, DateTime ReadAt);

public sealed record BlockedUserDto(Guid Id, string Name, string? AvatarUrl, DateTime BlockedAt);

/// <summary>A private attachment opened for streaming.</summary>
public sealed record ChatAttachmentFile(Stream Content, string ContentType);

// ---------- Requests ----------

public enum ConversationFilter { All = 0, Unread = 1, Archived = 2 }

public sealed class ConversationListQuery
{
    public const int MaxLimit = 50;
    private int _limit = 20;

    public ConversationFilter Filter { get; set; } = ConversationFilter.All;
    /// <summary>Search in the other user's name and the listing title.</summary>
    public string? Q { get; set; }
    /// <summary>Opaque cursor from the previous page.</summary>
    public string? Cursor { get; set; }
    public int Limit { get => _limit; set => _limit = Math.Clamp(value, 1, MaxLimit); }
}

public sealed class MessagesQuery
{
    public const int MaxLimit = 100;
    private int _limit = 30;

    /// <summary>Older messages than this message (scrolling up).</summary>
    public Guid? Before { get; set; }
    /// <summary>Newer messages than this message (catch-up after a reconnect).</summary>
    public Guid? After { get; set; }
    public int Limit { get => _limit; set => _limit = Math.Clamp(value, 1, MaxLimit); }
}

/// <summary>Start (or reopen) the conversation about a listing, optionally with a first message.</summary>
public sealed record StartConversationRequest(Guid ListingId, string? Body, Guid? ClientMessageId);

/// <summary>Text message or listing share. <see cref="ClientMessageId"/> makes retries safe.</summary>
public sealed record SendMessageRequest(Guid ClientMessageId, string? Body, Guid? SharedListingId);

public sealed record MarkReadRequest(Guid? UpToMessageId);

public sealed class StartConversationRequestValidator : AbstractValidator<StartConversationRequest>
{
    public StartConversationRequestValidator()
    {
        RuleFor(x => x.ListingId).NotEmpty();
        RuleFor(x => x.ClientMessageId).NotEmpty().When(x => !string.IsNullOrWhiteSpace(x.Body));
    }
}

public sealed class SendMessageRequestValidator : AbstractValidator<SendMessageRequest>
{
    public SendMessageRequestValidator()
    {
        RuleFor(x => x.ClientMessageId).NotEmpty();
    }
}
