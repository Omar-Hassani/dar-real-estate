using System.Linq.Expressions;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Realtime;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Notifications;
using RealEstate.Application.Features.Reports;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Entities.Moderation;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Chat;

/// <summary>
/// Conversations and messages. Every method takes the acting user's id explicitly: the same service runs inside
/// SignalR hub invocations (no reliable HttpContext there) and REST requests.
/// </summary>
public interface IChatService
{
    Task<CursorPage<ConversationListItemDto>> GetConversationsAsync(Guid userId, ConversationListQuery query, CancellationToken ct);
    Task<ChatUnreadDto> GetUnreadAsync(Guid userId, CancellationToken ct);
    Task<ConversationDto> StartAsync(Guid userId, StartConversationRequest request, CancellationToken ct);
    Task<ConversationDto> GetAsync(Guid userId, Guid conversationId, CancellationToken ct);
    Task<MessagesPage> GetMessagesAsync(Guid userId, Guid conversationId, MessagesQuery query, CancellationToken ct);

    Task<MessageDto> SendAsync(Guid userId, Guid conversationId, SendMessageRequest request, CancellationToken ct);
    Task<MessageDto> SendImageAsync(Guid userId, Guid conversationId, Guid clientMessageId, string? caption, FileUpload file, CancellationToken ct);
    Task MarkDeliveredAsync(Guid userId, IReadOnlyCollection<Guid> messageIds, CancellationToken ct);
    Task MarkReadAsync(Guid userId, Guid conversationId, Guid? upToMessageId, CancellationToken ct);

    Task SetArchivedAsync(Guid userId, Guid conversationId, bool archived, CancellationToken ct);
    Task DeleteForMeAsync(Guid userId, Guid conversationId, CancellationToken ct);
    Task<ReportCreatedDto> ReportAsync(Guid userId, Guid conversationId, CreateReportRequest request, CancellationToken ct);

    /// <summary>Checks participation and returns the other user (hub: typing / presence groups).</summary>
    Task<(Guid OtherUserId, bool IsBlocked)> GetCounterpartAsync(Guid userId, Guid conversationId, CancellationToken ct);
    /// <summary>Private image behind a signed URL.</summary>
    Task<ChatAttachmentFile> OpenAttachmentAsync(Guid conversationId, string file, string? token, CancellationToken ct);
}

public sealed partial class ChatService(
    IApplicationDbContext db,
    IChatContentFilter filter,
    IChatThrottle throttle,
    IRealtimeNotifier notifier,
    IFileStorage storage,
    IImageProcessor images,
    IPrivateUrlSigner signer,
    IOptions<ChatOptions> options,
    TimeProvider clock,
    INotificationService notifications,
    IBilingualTextProvider texts,
    ILogger<ChatService> logger) : IChatService
{
    private const int PreviewLength = 200;
    private const int MaxDeliveredBatch = 200;
    private const string ImageContentType = "image/webp";
    private readonly ChatOptions _o = options.Value;

    // =====================================================================================
    // Queries
    // =====================================================================================

    public async Task<CursorPage<ConversationListItemDto>> GetConversationsAsync(Guid userId, ConversationListQuery query, CancellationToken ct)
    {
        var q = db.Conversations.AsNoTracking().Where(VisibleTo(userId));

        q = query.Filter switch
        {
            ConversationFilter.Archived => q.Where(ArchivedFor(userId)),
            ConversationFilter.Unread => q.Where(Not(ArchivedFor(userId)))
                .Where(c => (c.InitiatorId == userId ? c.InitiatorUnreadCount : c.RecipientUnreadCount) > 0),
            _ => q.Where(Not(ArchivedFor(userId)))
        };

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var term = query.Q.Trim();
            q = q.Where(c =>
                (c.InitiatorId == userId ? c.Recipient.FullName : c.Initiator.FullName).Contains(term) ||
                (c.Listing.TitleAr != null && c.Listing.TitleAr.Contains(term)) ||
                (c.Listing.TitleEn != null && c.Listing.TitleEn.Contains(term)));
        }

        if (DecodeCursor(query.Cursor) is { } before)
            q = q.Where(c => c.LastMessageAt < before);

        var rows = await q
            .OrderByDescending(c => c.LastMessageAt).ThenByDescending(c => c.Id)
            .Take(query.Limit + 1)
            .Select(Row(userId, Lang.IsArabic))
            .ToListAsync(ct);

        var hasMore = rows.Count > query.Limit;
        if (hasMore) rows.RemoveAt(rows.Count - 1);
        var next = hasMore && rows[^1].LastMessageAt is { } last ? EncodeCursor(last) : null;
        return new CursorPage<ConversationListItemDto>(rows.Select(ToItem).ToList(), next);
    }

    public async Task<ChatUnreadDto> GetUnreadAsync(Guid userId, CancellationToken ct)
    {
        var counts = await db.Conversations.AsNoTracking()
            .Where(VisibleTo(userId))
            .Select(c => c.InitiatorId == userId ? c.InitiatorUnreadCount : c.RecipientUnreadCount)
            .Where(n => n > 0)
            .ToListAsync(ct);
        return new ChatUnreadDto(counts.Sum(), counts.Count);
    }

    public async Task<ConversationDto> GetAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var row = await db.Conversations.AsNoTracking()
                      .Where(c => c.Id == conversationId && (c.InitiatorId == userId || c.RecipientId == userId))
                      .Select(Row(userId, Lang.IsArabic))
                      .FirstOrDefaultAsync(ct)
                  ?? throw new NotFoundException("Entity.Conversation", conversationId);

        return new ConversationDto
        {
            Id = row.Id,
            Listing = row.Listing,
            OtherUser = row.OtherUser,
            IsInitiator = row.IsInitiator,
            UnreadCount = row.UnreadCount,
            IsArchived = IsArchived(row),
            BlockedByMe = row.BlockedByMe,
            CanReply = !row.BlockedByMe && !row.BlockedMe,
            CreatedAt = row.CreatedAt
        };
    }

    public async Task<MessagesPage> GetMessagesAsync(Guid userId, Guid conversationId, MessagesQuery query, CancellationToken ct)
    {
        var p = await LoadParticipantsAsync(userId, conversationId, ct);
        var clearedAt = p.ClearedAt(userId);

        var q = db.Messages.AsNoTracking().Where(m => m.ConversationId == conversationId);
        if (clearedAt is { } cleared) q = q.Where(m => m.CreatedAt > cleared);

        List<MessageRow> rows;
        bool hasMoreBefore = false, hasMoreAfter = false;

        if (query.After is { } afterId)
        {
            var anchor = await AnchorTimeAsync(conversationId, afterId, ct);
            rows = await q.Where(m => m.CreatedAt > anchor)
                .OrderBy(m => m.CreatedAt).Take(query.Limit + 1)
                .Select(MessageRowProjection).ToListAsync(ct);
            hasMoreAfter = rows.Count > query.Limit;
            if (hasMoreAfter) rows.RemoveAt(rows.Count - 1);
            hasMoreBefore = true;
        }
        else
        {
            if (query.Before is { } beforeId)
            {
                var anchor = await AnchorTimeAsync(conversationId, beforeId, ct);
                q = q.Where(m => m.CreatedAt < anchor);
                hasMoreAfter = true;
            }

            rows = await q.OrderByDescending(m => m.CreatedAt).Take(query.Limit + 1)
                .Select(MessageRowProjection).ToListAsync(ct);
            hasMoreBefore = rows.Count > query.Limit;
            if (hasMoreBefore) rows.RemoveAt(rows.Count - 1);
            rows.Reverse();
        }

        // Fetching the other side's messages proves they reached this device: ✓✓ for the sender.
        var undelivered = rows.Where(r => r.SenderId != userId && r.DeliveredAt is null).Select(r => r.Id).ToList();
        if (undelivered.Count > 0) await MarkDeliveredCoreAsync(userId, undelivered, ct);

        var listings = await LoadSharedListingsAsync(rows, Lang.IsArabic, ct);
        return new MessagesPage(rows.Select(r => ToDto(r, listings)).ToList(), hasMoreBefore, hasMoreAfter);
    }

    public async Task<(Guid OtherUserId, bool IsBlocked)> GetCounterpartAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var p = await LoadParticipantsAsync(userId, conversationId, ct);
        var other = p.Other(userId);
        return (other, await IsBlockedPairAsync(userId, other, ct));
    }

    public async Task<ChatAttachmentFile> OpenAttachmentAsync(Guid conversationId, string file, string? token, CancellationToken ct)
    {
        if (!AttachmentFileRegex().IsMatch(file)) throw new NotFoundException("Entity.Attachment");
        var key = AttachmentKey(conversationId, file);
        if (!signer.Validate(key, token)) throw new ForbiddenException("Chat.AttachmentLinkExpired");

        var stream = await storage.OpenReadAsync(key, StorageVisibility.Private, ct)
                     ?? throw new NotFoundException("Entity.Attachment");
        return new ChatAttachmentFile(stream, ImageContentType);
    }

    // =====================================================================================
    // Commands
    // =====================================================================================

    public async Task<ConversationDto> StartAsync(Guid userId, StartConversationRequest request, CancellationToken ct)
    {
        var listing = await db.Listings.AsNoTracking()
                          .Where(x => x.Id == request.ListingId)
                          .Select(x => new { x.OwnerId, x.Status })
                          .FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Entity.Listing", request.ListingId);
        if (listing.OwnerId == userId) throw new BusinessRuleException("Chat.OwnListing");

        var conversationId = await db.Conversations
            .Where(c => c.ListingId == request.ListingId && c.InitiatorId == userId)
            .Select(c => (Guid?)c.Id)
            .FirstOrDefaultAsync(ct);

        if (conversationId is null)
        {
            // A new conversation only about a live listing; an existing one stays usable afterwards.
            if (listing.Status != ListingStatus.Published) throw new BusinessRuleException("Chat.ListingUnavailable");
            if (await IsBlockedPairAsync(userId, listing.OwnerId, ct)) throw new BusinessRuleException("Chat.Blocked");

            var conversation = new Conversation { ListingId = request.ListingId, InitiatorId = userId, RecipientId = listing.OwnerId };
            db.Conversations.Add(conversation);
            try
            {
                await db.SaveChangesAsync(ct);
                conversationId = conversation.Id;
            }
            catch (DbUpdateException)
            {
                // Double click from two tabs: the unique (ListingId, InitiatorId) index kept the first one.
                // Stop tracking the rejected insert, or sending the first message below would try it again.
                db.Conversations.Remove(conversation);
                conversationId = await db.Conversations.AsNoTracking()
                                     .Where(c => c.ListingId == request.ListingId && c.InitiatorId == userId)
                                     .Select(c => (Guid?)c.Id)
                                     .FirstOrDefaultAsync(ct)
                                 ?? throw new ConflictException("Chat.StartFailed");
            }
        }

        if (!string.IsNullOrWhiteSpace(request.Body))
            await SendAsync(userId, conversationId.Value,
                new SendMessageRequest(request.ClientMessageId ?? Guid.NewGuid(), request.Body, null), ct);

        return await GetAsync(userId, conversationId.Value, ct);
    }

    public async Task<MessageDto> SendAsync(Guid userId, Guid conversationId, SendMessageRequest request, CancellationToken ct)
    {
        if (request.ClientMessageId == Guid.Empty) throw new BusinessRuleException("Chat.ClientIdRequired");
        if (await FindExistingAsync(userId, request.ClientMessageId, ct) is { } existing) return existing;

        if (request.Body is { Length: var length } && length > _o.MaxMessageLength)
            throw new BusinessRuleException("Chat.MessageTooLong", _o.MaxMessageLength);
        var body = filter.Clean(request.Body);
        if (body is null && request.SharedListingId is null) throw new BusinessRuleException("Chat.EmptyMessage");

        var p = await LoadParticipantsAsync(userId, conversationId, ct);
        await EnsureCanSendAsync(userId, p, ct);

        if (request.SharedListingId is { } sharedId &&
            !await db.Listings.AnyAsync(x => x.Id == sharedId && x.Status == ListingStatus.Published, ct))
            throw new BusinessRuleException("Chat.SharedListingUnavailable");

        throttle.EnsureCanSend(userId);

        var message = new Message
        {
            Id = Guid.NewGuid(),
            ConversationId = conversationId,
            SenderId = userId,
            ClientMessageId = request.ClientMessageId,
            MessageType = request.SharedListingId is null ? MessageType.Text : MessageType.ListingShare,
            Body = body,
            SharedListingId = request.SharedListingId
        };
        return await PersistAndPublishAsync(userId, p, message, ct);
    }

    public async Task<MessageDto> SendImageAsync(Guid userId, Guid conversationId, Guid clientMessageId, string? caption,
        FileUpload file, CancellationToken ct)
    {
        if (clientMessageId == Guid.Empty) throw new BusinessRuleException("Chat.ClientIdRequired");
        if (await FindExistingAsync(userId, clientMessageId, ct) is { } existing) return existing;

        if (file.Length > _o.MaxImageSizeMb * 1024L * 1024L)
            throw new BusinessRuleException("Chat.ImageTooLarge", _o.MaxImageSizeMb);
        if (caption is { Length: var length } && length > _o.MaxMessageLength)
            throw new BusinessRuleException("Chat.MessageTooLong", _o.MaxMessageLength);
        var body = filter.Clean(caption);

        var p = await LoadParticipantsAsync(userId, conversationId, ct);
        await EnsureCanSendAsync(userId, p, ct);
        throttle.EnsureCanSend(userId);

        ProcessedImage processed;
        try
        {
            processed = await images.ProcessListingImageAsync(file.Content, ct);
        }
        catch (InvalidImageException ex)
        {
            logger.LogInformation("Rejected chat image {File}: {Reason}", file.FileName, ex.Message);
            throw new BusinessRuleException("Chat.InvalidImage");
        }

        var messageId = Guid.NewGuid();
        var mainKey = AttachmentKey(conversationId, $"{messageId:N}.webp");
        var mediumKey = AttachmentKey(conversationId, $"{messageId:N}_md.webp");
        using (var main = new MemoryStream(processed.Main))
            await storage.SaveAsync(mainKey, main, ImageContentType, StorageVisibility.Private, ct);
        using (var medium = new MemoryStream(processed.Medium))
            await storage.SaveAsync(mediumKey, medium, ImageContentType, StorageVisibility.Private, ct);

        var message = new Message
        {
            Id = messageId,
            ConversationId = conversationId,
            SenderId = userId,
            ClientMessageId = clientMessageId,
            MessageType = MessageType.Image,
            Body = body,
            AttachmentUrl = mainKey,
            AttachmentThumbnailUrl = mediumKey,
            AttachmentWidth = processed.Width,
            AttachmentHeight = processed.Height
        };

        MessageDto? duplicate;
        try
        {
            duplicate = await InsertAsync(userId, message, ct);
        }
        catch
        {
            // Not stored => don't leave orphan files behind.
            await DeleteQuietlyAsync(mainKey);
            await DeleteQuietlyAsync(mediumKey);
            throw;
        }

        if (duplicate is not null)
        {
            // The same photo was stored by a concurrent retry: these copies are unused.
            await DeleteQuietlyAsync(mainKey);
            await DeleteQuietlyAsync(mediumKey);
            return duplicate;
        }

        // Stored: from here on the files belong to the message and are never deleted, whatever happens next.
        return await AfterInsertAsync(userId, p, message);
    }

    public Task MarkDeliveredAsync(Guid userId, IReadOnlyCollection<Guid> messageIds, CancellationToken ct) =>
        messageIds.Count == 0 ? Task.CompletedTask : MarkDeliveredCoreAsync(userId, messageIds.Distinct().Take(MaxDeliveredBatch).ToList(), ct);

    public async Task MarkReadAsync(Guid userId, Guid conversationId, Guid? upToMessageId, CancellationToken ct)
    {
        var p = await LoadParticipantsAsync(userId, conversationId, ct);
        var now = Now();
        var upTo = upToMessageId is { } id ? await AnchorTimeAsync(conversationId, id, ct) : now;

        var marked = await db.Messages
            .Where(m => m.ConversationId == conversationId && m.SenderId != userId && m.ReadAt == null && m.CreatedAt <= upTo)
            .ExecuteUpdateAsync(s => s
                .SetProperty(m => m.ReadAt, now)
                .SetProperty(m => m.DeliveredAt, m => m.DeliveredAt ?? now), ct);

        // Recomputed from the messages in the same statement (no separate count + write): a message arriving meanwhile
        // is either counted here or by the send path's own recompute — the badge converges to the truth.
        var messages = db.Messages;
        var conversation = db.Conversations.Where(c => c.Id == conversationId);
        if (p.IsInitiator(userId))
            await conversation.ExecuteUpdateAsync(s => s.SetProperty(c => c.InitiatorUnreadCount, c => messages.Count(m =>
                m.ConversationId == c.Id && m.SenderId != c.InitiatorId && m.ReadAt == null &&
                (c.InitiatorClearedAt == null || m.CreatedAt > c.InitiatorClearedAt))), CancellationToken.None);
        else
            await conversation.ExecuteUpdateAsync(s => s.SetProperty(c => c.RecipientUnreadCount, c => messages.Count(m =>
                m.ConversationId == c.Id && m.SenderId != c.RecipientId && m.ReadAt == null &&
                (c.RecipientClearedAt == null || m.CreatedAt > c.RecipientClearedAt))), CancellationToken.None);

        // The conversation's grouped bell item is read too.
        await PublishSafelyAsync(() => notifications.MarkGroupReadAsync(userId, ConversationGroupKey(conversationId), ct));

        if (marked == 0) return;

        await PublishSafelyAsync(async () =>
        {
            await notifier.MessagesReadAsync(p.Other(userId), new MessagesReadDto(conversationId, userId, upTo, now), ct);
            // My other tabs / devices: badge and inbox row.
            await notifier.ChatUnreadCountChangedAsync(userId, await GetUnreadAsync(userId, ct), ct);
            await PushConversationAsync(userId, conversationId, Lang.IsArabic, ct);
        });
    }

    public async Task SetArchivedAsync(Guid userId, Guid conversationId, bool archived, CancellationToken ct)
    {
        var conversation = await LoadTrackedAsync(userId, conversationId, ct);
        var at = archived ? Now() : (DateTime?)null;
        if (conversation.InitiatorId == userId) conversation.InitiatorArchivedAt = at;
        else conversation.RecipientArchivedAt = at;
        await db.SaveChangesAsync(ct);

        await PublishSafelyAsync(() => PushConversationAsync(userId, conversationId, Lang.IsArabic, ct));
    }

    public async Task DeleteForMeAsync(Guid userId, Guid conversationId, CancellationToken ct)
    {
        var conversation = await LoadTrackedAsync(userId, conversationId, ct);
        var now = Now();
        if (conversation.InitiatorId == userId)
        {
            conversation.InitiatorClearedAt = now;
            conversation.InitiatorArchivedAt = null;
            conversation.InitiatorUnreadCount = 0;
        }
        else
        {
            conversation.RecipientClearedAt = now;
            conversation.RecipientArchivedAt = null;
            conversation.RecipientUnreadCount = 0;
        }
        await db.SaveChangesAsync(ct);
        await PublishSafelyAsync(() => notifications.MarkGroupReadAsync(userId, ConversationGroupKey(conversationId), ct));

        await PublishSafelyAsync(async () =>
        {
            await notifier.ConversationRemovedAsync(userId, conversationId, ct);
            await notifier.ChatUnreadCountChangedAsync(userId, await GetUnreadAsync(userId, ct), ct);
        });
    }

    public async Task<ReportCreatedDto> ReportAsync(Guid userId, Guid conversationId, CreateReportRequest request, CancellationToken ct)
    {
        var p = await LoadParticipantsAsync(userId, conversationId, ct);

        var reason = await db.ReportReasons.AsNoTracking().FirstOrDefaultAsync(r => r.Id == request.ReasonId && r.IsActive, ct)
                     ?? throw new NotFoundException("Entity.ReportReason", request.ReasonId);
        if (!reason.AppliesToUser) throw new BusinessRuleException("Report.InvalidReason");

        if (await db.Reports.AnyAsync(r => r.ReporterId == userId && r.ConversationId == conversationId &&
                                           (r.Status == ReportStatus.Open || r.Status == ReportStatus.UnderReview), ct))
            throw new ConflictException("Report.Duplicate");

        var report = new Report
        {
            ReporterId = userId,
            ReportedUserId = p.Other(userId),
            ConversationId = conversationId,
            ReasonId = request.ReasonId,
            Details = request.Details?.Trim(),
            Status = ReportStatus.Open
        };
        db.Reports.Add(report);
        await db.SaveChangesAsync(ct);
        return new ReportCreatedDto(report.Id);
    }

    // =====================================================================================
    // Send pipeline
    // =====================================================================================

    private async Task<MessageDto> PersistAndPublishAsync(Guid senderId, Participants p, Message message, CancellationToken ct) =>
        await InsertAsync(senderId, message, ct) ?? await AfterInsertAsync(senderId, p, message);

    /// <summary>
    /// Stores the message. Returns null when stored, or the already-stored copy when the same ClientMessageId was sent
    /// twice at the same moment (two connections retrying). The caller's token is honoured only up to this commit.
    /// </summary>
    private async Task<MessageDto?> InsertAsync(Guid senderId, Message message, CancellationToken ct)
    {
        db.Messages.Add(message);
        try
        {
            await db.SaveChangesAsync(ct);
            return null;
        }
        catch (DbUpdateException)
        {
            // Stop tracking the rejected insert, or the next save in this scope would try it again.
            db.Messages.Remove(message);
            return await FindExistingAsync(senderId, message.ClientMessageId, CancellationToken.None) ?? throw new ConflictException("Chat.SendFailed");
        }
    }

    /// <summary>
    /// Everything after the commit uses CancellationToken.None: a sender closing the tab must not leave a stored
    /// message without its conversation summary (the inbox requires LastMessageAt) or unread counter.
    /// </summary>
    private async Task<MessageDto> AfterInsertAsync(Guid senderId, Participants p, Message message)
    {
        var ct = CancellationToken.None;
        var at = message.CreatedAt;
        var preview = Preview(message.Body);
        var type = message.MessageType;
        var messageId = message.Id;
        var messages = db.Messages;
        var conversation = db.Conversations.Where(c => c.Id == p.ConversationId);

        // One statement: the recipient's unread count is recomputed from the messages (never +1), so it converges to
        // the truth whatever the interleaving with MarkRead; an older message never overwrites a newer "last message".
        if (p.IsInitiator(senderId))
            await conversation.ExecuteUpdateAsync(s => s
                .SetProperty(c => c.RecipientUnreadCount, c => messages.Count(m => m.ConversationId == c.Id && m.SenderId != c.RecipientId &&
                    m.ReadAt == null && (c.RecipientClearedAt == null || m.CreatedAt > c.RecipientClearedAt)))
                .SetProperty(c => c.LastMessageId, c => c.LastMessageAt == null || c.LastMessageAt <= at ? messageId : c.LastMessageId)
                .SetProperty(c => c.LastMessageSenderId, c => c.LastMessageAt == null || c.LastMessageAt <= at ? senderId : c.LastMessageSenderId)
                .SetProperty(c => c.LastMessageType, c => c.LastMessageAt == null || c.LastMessageAt <= at ? type : c.LastMessageType)
                .SetProperty(c => c.LastMessagePreview, c => c.LastMessageAt == null || c.LastMessageAt <= at ? preview : c.LastMessagePreview)
                .SetProperty(c => c.LastMessageAt, c => c.LastMessageAt == null || c.LastMessageAt <= at ? at : c.LastMessageAt), ct);
        else
            await conversation.ExecuteUpdateAsync(s => s
                .SetProperty(c => c.InitiatorUnreadCount, c => messages.Count(m => m.ConversationId == c.Id && m.SenderId != c.InitiatorId &&
                    m.ReadAt == null && (c.InitiatorClearedAt == null || m.CreatedAt > c.InitiatorClearedAt)))
                .SetProperty(c => c.LastMessageId, c => c.LastMessageAt == null || c.LastMessageAt <= at ? messageId : c.LastMessageId)
                .SetProperty(c => c.LastMessageSenderId, c => c.LastMessageAt == null || c.LastMessageAt <= at ? senderId : c.LastMessageSenderId)
                .SetProperty(c => c.LastMessageType, c => c.LastMessageAt == null || c.LastMessageAt <= at ? type : c.LastMessageType)
                .SetProperty(c => c.LastMessagePreview, c => c.LastMessageAt == null || c.LastMessageAt <= at ? preview : c.LastMessagePreview)
                .SetProperty(c => c.LastMessageAt, c => c.LastMessageAt == null || c.LastMessageAt <= at ? at : c.LastMessageAt), ct);

        var senderArabic = Lang.IsArabic;
        var ack = await ToDtoAsync(message, senderArabic, ct);

        await PublishSafelyAsync(async () =>
        {
            var recipientId = p.Other(senderId);
            var recipient = await db.Users.AsNoTracking().Where(u => u.Id == recipientId)
                .Select(u => new { Arabic = u.PreferredLanguage == Language.Arabic }).FirstAsync(ct);
            var senderName = await db.Users.AsNoTracking().Where(u => u.Id == senderId).Select(u => u.FullName).FirstAsync(ct);

            var forRecipient = recipient.Arabic == senderArabic ? ack : await ToDtoAsync(message, recipient.Arabic, ct);
            await notifier.MessageReceivedAsync(recipientId, forRecipient, ct);
            await notifier.MessageReceivedAsync(senderId, ack, ct); // my other tabs / devices

            await PushConversationAsync(recipientId, p.ConversationId, recipient.Arabic, ct);
            await PushConversationAsync(senderId, p.ConversationId, senderArabic, ct);

            var unread = await GetUnreadAsync(recipientId, ct);
            await notifier.ChatUnreadCountChangedAsync(recipientId, unread with
            {
                Alert = new ChatAlertDto(p.ConversationId, message.Id, senderId, senderName, type, preview)
            }, ct);

            // Bell + push: one item per conversation while unread ("3 new messages from …"); push only without an open tab.
            await notifications.NotifyAsync(new NotificationMessage(recipientId, NotificationType.NewMessage,
                "Notification.NewMessage.Title", "Notification.NewMessage.Body")
            {
                TitleArgs = [senderName],
                BodyArgs = [NotificationPreview(type, preview)],
                GroupKey = ConversationGroupKey(p.ConversationId),
                GroupedTitleKey = "Notification.NewMessage.GroupedTitle",
                LinkPath = $"/dashboard/messages/{p.ConversationId}",
                Data = new { conversationId = p.ConversationId },
                PushOnlyWhenOffline = true,
                Critical = true
            }, ct);
        });

        return ack;
    }

    private async Task MarkDeliveredCoreAsync(Guid userId, IReadOnlyCollection<Guid> messageIds, CancellationToken ct)
    {
        var targets = await db.Messages.AsNoTracking()
            .Where(m => messageIds.Contains(m.Id) && m.SenderId != userId && m.DeliveredAt == null &&
                        (m.Conversation.InitiatorId == userId || m.Conversation.RecipientId == userId))
            .Select(m => new { m.Id, m.ConversationId, m.SenderId })
            .ToListAsync(ct);
        if (targets.Count == 0) return;

        var now = Now();
        var ids = targets.Select(t => t.Id).ToList();
        await db.Messages.Where(m => ids.Contains(m.Id) && m.DeliveredAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.DeliveredAt, now), ct);

        await PublishSafelyAsync(async () =>
        {
            foreach (var group in targets.GroupBy(t => new { t.ConversationId, t.SenderId }))
                await notifier.MessagesDeliveredAsync(group.Key.SenderId,
                    new MessagesDeliveredDto(group.Key.ConversationId, group.Select(t => t.Id).ToList(), now), ct);
        });
    }

    private async Task EnsureCanSendAsync(Guid userId, Participants p, CancellationToken ct)
    {
        if (await IsBlockedPairAsync(userId, p.Other(userId), ct)) throw new BusinessRuleException("Chat.Blocked");
        // Banned / deleted accounts can't receive new messages.
        var otherId = p.Other(userId);
        var now = clock.GetUtcNow();
        var otherActive = await db.Users.AnyAsync(u => u.Id == otherId && !u.IsDeleted &&
                                                       (u.LockoutEnd == null || u.LockoutEnd <= now), ct);
        if (!otherActive) throw new BusinessRuleException("Chat.RecipientUnavailable");
    }

    private async Task PushConversationAsync(Guid userId, Guid conversationId, bool arabic, CancellationToken ct)
    {
        var row = await db.Conversations.AsNoTracking()
            .Where(c => c.Id == conversationId)
            .Select(Row(userId, arabic))
            .FirstOrDefaultAsync(ct);
        if (row is not null) await notifier.ConversationUpdatedAsync(userId, ToItem(row), ct);
    }

    /// <summary>Realtime is best effort: the data is saved; clients resync on reconnect.</summary>
    private async Task PublishSafelyAsync(Func<Task> publish)
    {
        try
        {
            await publish();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Realtime publish failed");
        }
    }

    private async Task DeleteQuietlyAsync(string key)
    {
        try { await storage.DeleteAsync(key, StorageVisibility.Private, CancellationToken.None); }
        catch (Exception ex) { logger.LogWarning(ex, "Could not delete orphan chat file {Key}", key); }
    }

    // =====================================================================================
    // Loading helpers
    // =====================================================================================

    private sealed record Participants(Guid ConversationId, Guid InitiatorId, Guid RecipientId, DateTime? InitiatorClearedAt, DateTime? RecipientClearedAt)
    {
        public bool IsInitiator(Guid userId) => userId == InitiatorId;
        public Guid Other(Guid userId) => userId == InitiatorId ? RecipientId : InitiatorId;
        public DateTime? ClearedAt(Guid userId) => userId == InitiatorId ? InitiatorClearedAt : RecipientClearedAt;
    }

    /// <summary>Not a participant => 404 (the conversation's existence is not revealed).</summary>
    private async Task<Participants> LoadParticipantsAsync(Guid userId, Guid conversationId, CancellationToken ct) =>
        await db.Conversations.AsNoTracking()
            .Where(c => c.Id == conversationId && (c.InitiatorId == userId || c.RecipientId == userId))
            .Select(c => new Participants(c.Id, c.InitiatorId, c.RecipientId, c.InitiatorClearedAt, c.RecipientClearedAt))
            .FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("Entity.Conversation", conversationId);

    private async Task<Conversation> LoadTrackedAsync(Guid userId, Guid conversationId, CancellationToken ct) =>
        await db.Conversations.FirstOrDefaultAsync(c => c.Id == conversationId && (c.InitiatorId == userId || c.RecipientId == userId), ct)
        ?? throw new NotFoundException("Entity.Conversation", conversationId);

    private Task<bool> IsBlockedPairAsync(Guid a, Guid b, CancellationToken ct) =>
        db.UserBlocks.AnyAsync(x => (x.BlockerId == a && x.BlockedId == b) || (x.BlockerId == b && x.BlockedId == a), ct);

    private async Task<DateTime> AnchorTimeAsync(Guid conversationId, Guid messageId, CancellationToken ct) =>
        await db.Messages.AsNoTracking()
            .Where(m => m.Id == messageId && m.ConversationId == conversationId)
            .Select(m => (DateTime?)m.CreatedAt)
            .FirstOrDefaultAsync(ct)
        ?? throw new NotFoundException("Entity.Message", messageId);

    private async Task<MessageDto?> FindExistingAsync(Guid senderId, Guid clientMessageId, CancellationToken ct)
    {
        var row = await db.Messages.AsNoTracking()
            .Where(m => m.SenderId == senderId && m.ClientMessageId == clientMessageId)
            .Select(MessageRowProjection)
            .FirstOrDefaultAsync(ct);
        if (row is null) return null;
        var listings = await LoadSharedListingsAsync([row], Lang.IsArabic, ct);
        return ToDto(row, listings);
    }

    private async Task<MessageDto> ToDtoAsync(Message m, bool arabic, CancellationToken ct)
    {
        var row = new MessageRow(m.Id, m.ConversationId, m.ClientMessageId, m.SenderId, m.MessageType, m.Body,
            m.AttachmentUrl, m.AttachmentThumbnailUrl, m.AttachmentWidth, m.AttachmentHeight, m.SharedListingId,
            m.CreatedAt, m.DeliveredAt, m.ReadAt);
        var listings = await LoadSharedListingsAsync([row], arabic, ct);
        return ToDto(row, listings);
    }

    private async Task<Dictionary<Guid, ChatListingDto>> LoadSharedListingsAsync(IReadOnlyCollection<MessageRow> rows, bool arabic, CancellationToken ct)
    {
        var ids = rows.Where(r => r.SharedListingId is not null).Select(r => r.SharedListingId!.Value).Distinct().ToList();
        if (ids.Count == 0) return [];
        // IgnoreQueryFilters: a shared listing that was deleted later still renders (as unavailable) instead of vanishing.
        return await db.Listings.AsNoTracking().IgnoreQueryFilters()
            .Where(x => ids.Contains(x.Id))
            .Select(ListingProjection(arabic))
            .ToDictionaryAsync(x => x.Id, ct);
    }

    // =====================================================================================
    // Projections and mapping
    // =====================================================================================

    private sealed record MessageRow(
        Guid Id, Guid ConversationId, Guid ClientMessageId, Guid SenderId, MessageType Type, string? Body,
        string? AttachmentKey, string? ThumbnailKey, int? Width, int? Height, Guid? SharedListingId,
        DateTime CreatedAt, DateTime? DeliveredAt, DateTime? ReadAt);

    private static readonly Expression<Func<Message, MessageRow>> MessageRowProjection = m => new MessageRow(
        m.Id, m.ConversationId, m.ClientMessageId, m.SenderId, m.MessageType, m.Body,
        m.AttachmentUrl, m.AttachmentThumbnailUrl, m.AttachmentWidth, m.AttachmentHeight, m.SharedListingId,
        m.CreatedAt, m.DeliveredAt, m.ReadAt);

    private MessageDto ToDto(MessageRow r, IReadOnlyDictionary<Guid, ChatListingDto> listings) => new()
    {
        Id = r.Id,
        ConversationId = r.ConversationId,
        ClientMessageId = r.ClientMessageId,
        SenderId = r.SenderId,
        Type = r.Type,
        Body = r.Body,
        Attachment = r.AttachmentKey is null
            ? null
            : new ChatAttachmentDto(AttachmentUrl(r.ConversationId, r.AttachmentKey),
                r.ThumbnailKey is null ? null : AttachmentUrl(r.ConversationId, r.ThumbnailKey), r.Width, r.Height),
        SharedListing = r.SharedListingId is { } id && listings.TryGetValue(id, out var listing) ? listing : null,
        CreatedAt = r.CreatedAt,
        DeliveredAt = r.DeliveredAt,
        ReadAt = r.ReadAt
    };

    private static Expression<Func<Listing, ChatListingDto>> ListingProjection(bool ar) => x => new ChatListingDto(
        x.Id, x.ReferenceNumber, x.Slug,
        ar ? x.TitleAr ?? x.TitleEn : x.TitleEn ?? x.TitleAr,
        x.Media.Where(m => m.IsPrimary).Select(m => m.ThumbnailUrl ?? m.Url).FirstOrDefault(),
        x.IsDeleted ? ListingStatus.Expired : x.Status,
        new PriceDto
        {
            Amount = x.Price,
            Currency = x.Currency.Code,
            AmountUsd = x.PriceInUsd,
            AmountSyp = x.Currency.Code == ListingProjections.Syp ? x.Price : null
        },
        ar ? x.City.NameAr : x.City.NameEn);

    /// <summary>Everything the inbox row and the conversation header need, seen from the requesting user.</summary>
    private sealed class ConversationRow
    {
        public Guid Id { get; init; }
        public bool IsInitiator { get; init; }
        public ChatListingDto Listing { get; init; } = default!;
        public ChatUserDto OtherUser { get; init; } = default!;
        public Guid? LastMessageId { get; init; }
        public Guid? LastMessageSenderId { get; init; }
        public MessageType? LastMessageType { get; init; }
        public string? LastMessagePreview { get; init; }
        public DateTime? LastMessageAt { get; init; }
        public DateTime? LastDeliveredAt { get; init; }
        public DateTime? LastReadAt { get; init; }
        public int UnreadCount { get; init; }
        public DateTime? ArchivedAt { get; init; }
        public DateTime? ClearedAt { get; init; }
        public bool BlockedByMe { get; init; }
        public bool BlockedMe { get; init; }
        public DateTime CreatedAt { get; init; }
    }

    private Expression<Func<Conversation, ConversationRow>> Row(Guid me, bool ar)
    {
        var blocks = db.UserBlocks;
        var messages = db.Messages;
        return c => new ConversationRow
        {
            Id = c.Id,
            IsInitiator = c.InitiatorId == me,
            Listing = new ChatListingDto(
                c.Listing.Id, c.Listing.ReferenceNumber, c.Listing.Slug,
                ar ? c.Listing.TitleAr ?? c.Listing.TitleEn : c.Listing.TitleEn ?? c.Listing.TitleAr,
                c.Listing.Media.Where(m => m.IsPrimary).Select(m => m.ThumbnailUrl ?? m.Url).FirstOrDefault(),
                c.Listing.Status,
                new PriceDto
                {
                    Amount = c.Listing.Price,
                    Currency = c.Listing.Currency.Code,
                    AmountUsd = c.Listing.PriceInUsd,
                    AmountSyp = c.Listing.Currency.Code == ListingProjections.Syp ? c.Listing.Price : null
                },
                ar ? c.Listing.City.NameAr : c.Listing.City.NameEn),
            // Field-by-field conditionals (instead of picking a navigation) translate to plain CASE expressions.
            OtherUser = new ChatUserDto(
                c.InitiatorId == me ? c.RecipientId : c.InitiatorId,
                c.InitiatorId == me ? c.Recipient.FullName : c.Initiator.FullName,
                c.InitiatorId == me ? c.Recipient.ProfileImageUrl : c.Initiator.ProfileImageUrl,
                c.InitiatorId == me
                    ? c.Recipient.VerificationStatus == VerificationStatus.Verified
                    : c.Initiator.VerificationStatus == VerificationStatus.Verified,
                c.InitiatorId == me
                    ? (c.Recipient.Agency == null ? null : ar ? c.Recipient.Agency.NameAr : c.Recipient.Agency.NameEn)
                    : (c.Initiator.Agency == null ? null : ar ? c.Initiator.Agency.NameAr : c.Initiator.Agency.NameEn)),
            LastMessageId = c.LastMessageId,
            LastMessageSenderId = c.LastMessageSenderId,
            LastMessageType = c.LastMessageType,
            LastMessagePreview = c.LastMessagePreview,
            LastMessageAt = c.LastMessageAt,
            LastDeliveredAt = messages.Where(m => m.Id == c.LastMessageId).Select(m => m.DeliveredAt).FirstOrDefault(),
            LastReadAt = messages.Where(m => m.Id == c.LastMessageId).Select(m => m.ReadAt).FirstOrDefault(),
            UnreadCount = c.InitiatorId == me ? c.InitiatorUnreadCount : c.RecipientUnreadCount,
            ArchivedAt = c.InitiatorId == me ? c.InitiatorArchivedAt : c.RecipientArchivedAt,
            ClearedAt = c.InitiatorId == me ? c.InitiatorClearedAt : c.RecipientClearedAt,
            BlockedByMe = blocks.Any(b => b.BlockerId == me && b.BlockedId == (c.InitiatorId == me ? c.RecipientId : c.InitiatorId)),
            BlockedMe = blocks.Any(b => b.BlockedId == me && b.BlockerId == (c.InitiatorId == me ? c.RecipientId : c.InitiatorId)),
            CreatedAt = c.CreatedAt
        };
    }

    private static ConversationListItemDto ToItem(ConversationRow r)
    {
        var lastVisible = r.LastMessageId is not null && r.LastMessageAt is { } at && (r.ClearedAt is null || at > r.ClearedAt);
        return new ConversationListItemDto
        {
            Id = r.Id,
            Listing = r.Listing,
            OtherUser = r.OtherUser,
            LastMessage = lastVisible
                ? new LastMessageDto(r.LastMessageId!.Value, r.LastMessageSenderId ?? Guid.Empty, r.LastMessageType ?? MessageType.Text,
                    r.LastMessagePreview, r.LastMessageAt!.Value,
                    r.LastReadAt is not null ? MessageDeliveryState.Read
                    : r.LastDeliveredAt is not null ? MessageDeliveryState.Delivered
                    : MessageDeliveryState.Sent)
                : null,
            UnreadCount = r.UnreadCount,
            IsArchived = IsArchived(r),
            IsBlocked = r.BlockedByMe || r.BlockedMe
        };
    }

    /// <summary>Archived until a newer message arrives.</summary>
    private static bool IsArchived(ConversationRow r) =>
        r.ArchivedAt is { } archived && (r.LastMessageAt is null || r.LastMessageAt <= archived);

    /// <summary>In my inbox: has messages, and not "deleted for me" since the last one.</summary>
    private static Expression<Func<Conversation, bool>> VisibleTo(Guid me) => c =>
        c.LastMessageAt != null &&
        ((c.InitiatorId == me && (c.InitiatorClearedAt == null || c.LastMessageAt > c.InitiatorClearedAt)) ||
         (c.RecipientId == me && (c.RecipientClearedAt == null || c.LastMessageAt > c.RecipientClearedAt)));

    private static Expression<Func<Conversation, bool>> ArchivedFor(Guid me) => c =>
        (c.InitiatorId == me ? c.InitiatorArchivedAt : c.RecipientArchivedAt) != null &&
        c.LastMessageAt <= (c.InitiatorId == me ? c.InitiatorArchivedAt : c.RecipientArchivedAt);

    private static Expression<Func<T, bool>> Not<T>(Expression<Func<T, bool>> predicate) =>
        Expression.Lambda<Func<T, bool>>(Expression.Not(predicate.Body), predicate.Parameters);

    // =====================================================================================
    // Small helpers
    // =====================================================================================

    private DateTime Now() => clock.GetUtcNow().UtcDateTime;

    private static string? Preview(string? body) =>
        body is null ? null : body.Length <= PreviewLength ? body : body[..(PreviewLength - 1)] + "…";

    private static string AttachmentKey(Guid conversationId, string file) => $"chat/{conversationId:N}/{file}";

    public static string ConversationGroupKey(Guid conversationId) => $"conversation:{conversationId:N}";

    /// <summary>Notification body: the text itself, or "Photo" / "Shared a listing" in each language.</summary>
    private object NotificationPreview(MessageType type, string? preview) => type switch
    {
        MessageType.Image when string.IsNullOrEmpty(preview) => texts.Get("Chat.Preview.Photo"),
        MessageType.ListingShare => texts.Get("Chat.Preview.Listing"),
        _ => (object?)preview ?? string.Empty
    };

    /// <summary>Relative API URL with a signed token (the client prefixes the API origin, like /uploads URLs).</summary>
    private string AttachmentUrl(Guid conversationId, string key)
    {
        var file = key[(key.LastIndexOf('/') + 1)..];
        var token = signer.CreateToken(key, TimeSpan.FromMinutes(_o.AttachmentUrlLifetimeMinutes));
        return $"/api/v1/conversations/{conversationId}/attachments/{file}?t={Uri.EscapeDataString(token)}";
    }

    private static string EncodeCursor(DateTime at) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(at.Ticks.ToString(System.Globalization.CultureInfo.InvariantCulture)))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static DateTime? DecodeCursor(string? cursor)
    {
        if (string.IsNullOrWhiteSpace(cursor)) return null;
        try
        {
            var b64 = cursor.Replace('-', '+').Replace('_', '/');
            b64 = b64.PadRight(b64.Length + (4 - b64.Length % 4) % 4, '=');
            var text = Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            return long.TryParse(text, out var ticks) && ticks > 0 && ticks < DateTime.MaxValue.Ticks
                ? new DateTime(ticks, DateTimeKind.Utc)
                : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    [GeneratedRegex("^[0-9a-f]{32}(_md)?\\.webp$")]
    private static partial Regex AttachmentFileRegex();
}
