using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealEstate.API.Contracts;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Notifications;

namespace RealEstate.API.Controllers.V1;

/// <summary>
/// The bell and notification settings. New notifications and unread-count changes are pushed live over the
/// NotificationHub (/hubs/notifications); these endpoints load the list and change state.
/// </summary>
[Route("api/v{version:apiVersion}/notifications"), Authorize]
public sealed class NotificationsController(
    INotificationService notifications,
    INotificationSettingsService settings,
    ICurrentUserService currentUser) : ApiControllerBase
{
    private Guid UserId => currentUser.RequireUserId();

    /// <summary>My notifications, newest first. Optional ?type= and ?unreadOnly=true.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<NotificationDto>>>> Get([FromQuery] NotificationListQuery query, CancellationToken ct) =>
        Success(await notifications.GetAsync(UserId, query, ct));

    [HttpGet("unread-count")]
    public async Task<ActionResult<ApiResponse<NotificationUnreadDto>>> UnreadCount(CancellationToken ct) =>
        Success(await notifications.GetUnreadCountAsync(UserId, ct));

    [HttpPost("{id:guid}/read")]
    public async Task<ActionResult<ApiResponse<object>>> MarkRead(Guid id, CancellationToken ct)
    {
        await notifications.MarkReadAsync(UserId, id, ct);
        return Success();
    }

    [HttpPost("read-all")]
    public async Task<ActionResult<ApiResponse<object>>> MarkAllRead(CancellationToken ct)
    {
        await notifications.MarkAllReadAsync(UserId, ct);
        return Success("Notification.AllRead");
    }

    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(Guid id, CancellationToken ct)
    {
        await notifications.DeleteAsync(UserId, id, ct);
        return Success("Notification.Deleted");
    }

    /// <summary>Type × channel matrix (with defaults), quiet hours, sound, weekly digest.</summary>
    [HttpGet("settings")]
    public async Task<ActionResult<ApiResponse<NotificationSettingsDto>>> GetSettings(CancellationToken ct) =>
        Success(await settings.GetAsync(UserId, ct));

    /// <summary>Saves the settings. Preferences may contain only the changed cells; in-app cannot be turned off.</summary>
    [HttpPut("settings")]
    public async Task<ActionResult<ApiResponse<NotificationSettingsDto>>> UpdateSettings(UpdateNotificationSettingsRequest request, CancellationToken ct) =>
        Success(await settings.UpdateAsync(UserId, request, ct), "Notification.SettingsSaved");
}
