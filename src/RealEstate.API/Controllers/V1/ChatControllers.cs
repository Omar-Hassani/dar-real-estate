using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RealEstate.API.Contracts;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Security;
using RealEstate.Application.Features.Chat;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Reports;
using static RealEstate.API.Extensions.ServiceCollectionExtensions;

namespace RealEstate.API.Controllers.V1;

/// <summary>
/// Conversations about listings. Live updates come over the ChatHub (/hubs/chat); these endpoints load history and are the
/// fallback when the WebSocket is down. Sending is idempotent per clientMessageId.
/// </summary>
[Route("api/v{version:apiVersion}/conversations"), Authorize]
public sealed class ConversationsController(IChatService chat, ICurrentUserService currentUser) : ApiControllerBase
{
    private Guid UserId => currentUser.RequireUserId();

    /// <summary>My inbox, newest first. Filter: All | Unread | Archived. Pass nextCursor back as ?cursor= for older items.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<CursorPage<ConversationListItemDto>>>> Get([FromQuery] ConversationListQuery query, CancellationToken ct) =>
        Success(await chat.GetConversationsAsync(UserId, query, ct));

    /// <summary>Badge: total unread messages and the number of conversations with unread messages.</summary>
    [HttpGet("unread-count")]
    public async Task<ActionResult<ApiResponse<ChatUnreadDto>>> UnreadCount(CancellationToken ct) =>
        Success(await chat.GetUnreadAsync(UserId, ct));

    /// <summary>Start the conversation about a listing (or get the existing one), optionally with a first message.</summary>
    [HttpPost, Authorize(Policy = Policies.PhoneVerified)]
    public async Task<ActionResult<ApiResponse<ConversationDto>>> Start(StartConversationRequest request, CancellationToken ct) =>
        Success(await chat.StartAsync(UserId, request, ct));

    /// <summary>Conversation header: listing, other user, block state.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<ConversationDto>>> GetById(Guid id, CancellationToken ct) =>
        Success(await chat.GetAsync(UserId, id, ct));

    /// <summary>Messages, oldest first. ?before={messageId} = older page; ?after={messageId} = catch-up after a reconnect.</summary>
    [HttpGet("{id:guid}/messages")]
    public async Task<ActionResult<ApiResponse<MessagesPage>>> Messages(Guid id, [FromQuery] MessagesQuery query, CancellationToken ct) =>
        Success(await chat.GetMessagesAsync(UserId, id, query, ct));

    /// <summary>Send a text message or share a listing (REST fallback of the hub's SendMessage).</summary>
    [HttpPost("{id:guid}/messages")]
    public async Task<ActionResult<ApiResponse<MessageDto>>> Send(Guid id, SendMessageRequest request, CancellationToken ct) =>
        Success(await chat.SendAsync(UserId, id, request, ct));

    /// <summary>Upload and send one image (max 10 MB) with an optional caption.</summary>
    [HttpPost("{id:guid}/messages/image"), EnableRateLimiting(RateLimits.Upload)]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [Consumes("multipart/form-data")]
    public async Task<ActionResult<ApiResponse<MessageDto>>> SendImage(Guid id, IFormFile file, [FromForm] Guid clientMessageId,
        [FromForm] string? caption, CancellationToken ct)
    {
        var upload = ToUpload(file);
        await using (upload.Content)
            return Success(await chat.SendImageAsync(UserId, id, clientMessageId, caption, upload, ct));
    }

    /// <summary>
    /// A private chat image. Anonymous on purpose: &lt;img&gt; can't send the JWT, so access is granted by the signed,
    /// expiring ?t= token that only participants receive inside MessageDto.
    /// </summary>
    [HttpGet("{id:guid}/attachments/{file}"), AllowAnonymous]
    [ProducesResponseType(typeof(FileStreamResult), StatusCodes.Status200OK)]
    public async Task<IActionResult> Attachment(Guid id, string file, [FromQuery(Name = "t")] string? token, CancellationToken ct)
    {
        var attachment = await chat.OpenAttachmentAsync(id, file, token, ct);
        // Private: browsers may cache it, shared caches / CDNs must not.
        Response.Headers.CacheControl = "private, max-age=86400";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(attachment.Content, attachment.ContentType);
    }

    /// <summary>Mark as read up to a message (or everything when upToMessageId is omitted).</summary>
    [HttpPost("{id:guid}/read")]
    public async Task<ActionResult<ApiResponse<object>>> MarkRead(Guid id, MarkReadRequest? request, CancellationToken ct)
    {
        await chat.MarkReadAsync(UserId, id, request?.UpToMessageId, ct);
        return Success();
    }

    /// <summary>Archive for me (comes back to the inbox when a new message arrives).</summary>
    [HttpPost("{id:guid}/archive")]
    public async Task<ActionResult<ApiResponse<object>>> Archive(Guid id, CancellationToken ct)
    {
        await chat.SetArchivedAsync(UserId, id, true, ct);
        return Success("Chat.Archived");
    }

    [HttpDelete("{id:guid}/archive")]
    public async Task<ActionResult<ApiResponse<object>>> Unarchive(Guid id, CancellationToken ct)
    {
        await chat.SetArchivedAsync(UserId, id, false, ct);
        return Success("Chat.Unarchived");
    }

    /// <summary>Delete for me only: the history disappears on my side; the other side keeps it.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(Guid id, CancellationToken ct)
    {
        await chat.DeleteForMeAsync(UserId, id, ct);
        return Success("Chat.Deleted");
    }

    /// <summary>Report the conversation (the other participant) to the moderators.</summary>
    [HttpPost("{id:guid}/report"), EnableRateLimiting(RateLimits.Report)]
    public async Task<ActionResult<ApiResponse<ReportCreatedDto>>> Report(Guid id, CreateReportRequest request, CancellationToken ct) =>
        Success(await chat.ReportAsync(UserId, id, request, ct), "Report.Created");
}

/// <summary>Blocking users (no messages either way).</summary>
[Route("api/v{version:apiVersion}/users"), Authorize]
public sealed class UserBlocksController(IUserBlockService blocks, ICurrentUserService currentUser) : ApiControllerBase
{
    private Guid UserId => currentUser.RequireUserId();

    /// <summary>Users I blocked.</summary>
    [HttpGet("me/blocked")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<BlockedUserDto>>>> Blocked(CancellationToken ct) =>
        Success(await blocks.GetBlockedAsync(UserId, ct));

    /// <summary>Block (idempotent).</summary>
    [HttpPost("{id:guid}/block")]
    public async Task<ActionResult<ApiResponse<object>>> Block(Guid id, CancellationToken ct)
    {
        await blocks.BlockAsync(UserId, id, ct);
        return Success("Chat.UserBlocked");
    }

    /// <summary>Unblock (idempotent).</summary>
    [HttpDelete("{id:guid}/block")]
    public async Task<ActionResult<ApiResponse<object>>> Unblock(Guid id, CancellationToken ct)
    {
        await blocks.UnblockAsync(UserId, id, ct);
        return Success("Chat.UserUnblocked");
    }
}
