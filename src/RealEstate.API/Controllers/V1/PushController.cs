using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RealEstate.API.Contracts;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Notifications;
using static RealEstate.API.Extensions.ServiceCollectionExtensions;

namespace RealEstate.API.Controllers.V1;

/// <summary>Browser push (Web Push / VAPID): the public key for the service worker and this browser's subscription.</summary>
[Route("api/v{version:apiVersion}/push"), Authorize]
public sealed class PushController(IPushSubscriptionService push, ICurrentUserService currentUser) : ApiControllerBase
{
    private Guid UserId => currentUser.RequireUserId();

    /// <summary>Whether push is available on this server, and the VAPID public key for PushManager.subscribe().</summary>
    [HttpGet("vapid-public-key"), AllowAnonymous]
    public ActionResult<ApiResponse<PushConfigDto>> PublicKey() => Success(push.GetConfig());

    /// <summary>Registers (or refreshes) this browser's subscription for the signed-in user.</summary>
    [HttpPost("subscriptions")]
    public async Task<ActionResult<ApiResponse<object>>> Subscribe(PushSubscriptionRequest request, CancellationToken ct)
    {
        await push.SubscribeAsync(UserId, request, ct);
        return Success("Push.Subscribed");
    }

    /// <summary>Removes this browser's subscription (turning push off here, or before signing out).</summary>
    [HttpDelete("subscriptions")]
    public async Task<ActionResult<ApiResponse<object>>> Unsubscribe(UnsubscribePushRequest request, CancellationToken ct)
    {
        await push.UnsubscribeAsync(UserId, request.Endpoint, ct);
        return Success("Push.Unsubscribed");
    }

    /// <summary>Sends a test notification to all my devices now.</summary>
    [HttpPost("test"), EnableRateLimiting(RateLimits.PushTest)]
    public async Task<ActionResult<ApiResponse<PushTestResultDto>>> Test(CancellationToken ct)
    {
        var result = await push.SendTestAsync(UserId, ct);
        return Success(result, "Push.TestSent", result.Sent);
    }
}
