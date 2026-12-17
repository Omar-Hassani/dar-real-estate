using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealEstate.API.Contracts;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Common.Security;
using RealEstate.Application.Features.Admin;
using RealEstate.Domain.Enums;

namespace RealEstate.API.Controllers.V1.Admin;

/// <summary>Moderation queue and decisions (Moderator / Admin).</summary>
[Route("api/v{version:apiVersion}/admin/listings"), Authorize(Policy = Policies.CanModerate)]
public sealed class AdminListingsController(IAdminModerationService moderation) : ApiControllerBase
{
    /// <summary>Listings waiting for review (oldest first), with fraud risk and duplicate-image flags.</summary>
    [HttpGet("pending")]
    public async Task<ActionResult<ApiResponse<PagedResult<ModerationItemDto>>>> GetPending([FromQuery] PendingListingsQuery query, CancellationToken ct) =>
        Success(await moderation.GetPendingAsync(query, ct));

    /// <summary>Full listing incl. both languages, deleted state, moderation history and open reports.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<AdminListingDto>>> Get(Guid id, CancellationToken ct) =>
        Success(await moderation.GetListingAsync(id, ct));

    /// <summary>Approve → Published (expiry = now + 60 days). Notifies the owner.</summary>
    [HttpPost("{id:guid}/approve")]
    public async Task<ActionResult<ApiResponse<object>>> Approve(Guid id, ApproveListingRequest request, CancellationToken ct)
    {
        await moderation.ApproveAsync(id, request, ct);
        return Success("Admin.ListingApproved");
    }

    /// <summary>Reject with a reason shown to the owner.</summary>
    [HttpPost("{id:guid}/reject")]
    public async Task<ActionResult<ApiResponse<object>>> Reject(Guid id, RejectListingRequest request, CancellationToken ct)
    {
        await moderation.RejectAsync(id, request, ct);
        return Success("Admin.ListingRejected");
    }

    /// <summary>Take down a published listing.</summary>
    [HttpPost("{id:guid}/unpublish")]
    public async Task<ActionResult<ApiResponse<object>>> Unpublish(Guid id, UnpublishListingRequest request, CancellationToken ct)
    {
        await moderation.UnpublishAsync(id, request, ct);
        return Success("Admin.ListingUnpublished");
    }
}

[Route("api/v{version:apiVersion}/admin/reports"), Authorize(Policy = Policies.CanModerate)]
public sealed class AdminReportsController(IAdminModerationService moderation) : ApiControllerBase
{
    /// <summary>Reports (open first).</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<AdminReportDto>>>> Get([FromQuery] AdminReportsQuery query, CancellationToken ct) =>
        Success(await moderation.GetReportsAsync(query, ct));

    /// <summary>Handle a report (status, action taken, note). "ListingRemoved" also unpublishes the listing.</summary>
    [HttpPut("{id:guid}")]
    public async Task<ActionResult<ApiResponse<object>>> Handle(Guid id, HandleReportRequest request, CancellationToken ct)
    {
        await moderation.HandleReportAsync(id, request, ct);
        return Success("Admin.ReportUpdated");
    }
}

[Route("api/v{version:apiVersion}/admin/users"), Authorize(Policy = Policies.AdminOnly)]
public sealed class AdminUsersController(IAdminUserService users) : ApiControllerBase
{
    /// <summary>Search users by name / phone / email.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<AdminUserDto>>>> Get([FromQuery] AdminUsersQuery query, CancellationToken ct) =>
        Success(await users.GetUsersAsync(query, ct));

    /// <summary>User details with roles and stats.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<AdminUserDetailsDto>>> GetOne(Guid id, CancellationToken ct) =>
        Success(await users.GetUserAsync(id, ct));

    /// <summary>Ban (until a date or permanently): locks the account, revokes sessions, unpublishes live listings.</summary>
    [HttpPost("{id:guid}/ban")]
    public async Task<ActionResult<ApiResponse<object>>> Ban(Guid id, BanUserRequest request, CancellationToken ct)
    {
        await users.BanAsync(id, request, ct);
        return Success("Admin.UserBanned");
    }

    /// <summary>Lift a ban.</summary>
    [HttpPost("{id:guid}/unban")]
    public async Task<ActionResult<ApiResponse<object>>> Unban(Guid id, CancellationToken ct)
    {
        await users.UnbanAsync(id, ct);
        return Success("Admin.UserUnbanned");
    }

    /// <summary>Set roles (User is always kept). Valid: User, Agency, Moderator, Admin.</summary>
    [HttpPut("{id:guid}/roles")]
    public async Task<ActionResult<ApiResponse<object>>> SetRoles(Guid id, SetRolesRequest request, CancellationToken ct)
    {
        await users.SetRolesAsync(id, request, ct);
        return Success("Admin.RolesUpdated");
    }
}

[Route("api/v{version:apiVersion}/admin/agencies"), Authorize(Policy = Policies.CanModerate)]
public sealed class AdminAgenciesController(IAdminAgencyService agencies) : ApiControllerBase
{
    /// <summary>Agencies (pending verification first).</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<AdminAgencyDto>>>> Get([FromQuery] AdminAgenciesQuery query, CancellationToken ct) =>
        Success(await agencies.GetAgenciesAsync(query, ct));

    /// <summary>Agency details with its verification documents.</summary>
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<ApiResponse<AdminAgencyDetailsDto>>> GetOne(Guid id, CancellationToken ct) =>
        Success(await agencies.GetAgencyAsync(id, ct));

    /// <summary>Download a verification document (streamed from private storage).</summary>
    [HttpGet("{id:guid}/documents/{documentId:guid}")]
    [Produces("application/octet-stream")]
    public async Task<IActionResult> GetDocument(Guid id, Guid documentId, CancellationToken ct)
    {
        var file = await agencies.GetDocumentAsync(id, documentId, ct);
        return File(file.Content, file.ContentType, file.FileName);
    }

    /// <summary>Verify: grants the Agency role to the owner and agents and attaches their listings.</summary>
    [HttpPost("{id:guid}/verify")]
    public async Task<ActionResult<ApiResponse<object>>> Verify(Guid id, VerifyAgencyRequest request, CancellationToken ct)
    {
        await agencies.VerifyAsync(id, request, ct);
        return Success("Admin.AgencyVerified");
    }

    /// <summary>Reject with a reason (the owner can upload new documents).</summary>
    [HttpPost("{id:guid}/reject")]
    public async Task<ActionResult<ApiResponse<object>>> Reject(Guid id, RejectAgencyRequest request, CancellationToken ct)
    {
        await agencies.RejectAsync(id, request, ct);
        return Success("Admin.AgencyRejected");
    }
}

[Route("api/v{version:apiVersion}/admin/exchange-rates"), Authorize(Policy = Policies.AdminOnly)]
public sealed class AdminExchangeRatesController(IAdminExchangeRateService rates) : ApiControllerBase
{
    /// <summary>Rate history with source (API provider / manual).</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AdminRateDto>>>> Get(
        [FromQuery] ExchangeRateType? type, [FromQuery] int days = 30, CancellationToken ct = default) =>
        Success(await rates.GetAsync(type, days, ct));

    /// <summary>Manual parallel-market rate; optional lockedUntil pauses the automatic sync. Recalculates SYP listings.</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<AdminRateDto>>> SetManual(SetManualRateRequest request, CancellationToken ct) =>
        Success(await rates.SetManualAsync(request, ct), "Admin.RateSaved");

    /// <summary>Remove the manual lock and resume the API sync immediately.</summary>
    [HttpDelete("lock")]
    public async Task<ActionResult<ApiResponse<object>>> Unlock(CancellationToken ct)
    {
        await rates.UnlockAsync(ct);
        return Success("Admin.RateUnlocked");
    }

    /// <summary>Fetch from the providers now.</summary>
    [HttpPost("sync")]
    public async Task<ActionResult<ApiResponse<object>>> Sync(CancellationToken ct) =>
        Success(await rates.SyncNowAsync(ct) ? "Admin.RateSaved" : "Admin.RateSyncUnchanged");
}

[Route("api/v{version:apiVersion}/admin/stats"), Authorize(Policy = Policies.CanModerate)]
public sealed class AdminStatsController(IAdminStatsService stats) : ApiControllerBase
{
    /// <summary>Dashboard overview for the last N days (default 30).</summary>
    [HttpGet("overview")]
    public async Task<ActionResult<ApiResponse<AdminStatsDto>>> Overview([FromQuery] int days = 30, CancellationToken ct = default) =>
        Success(await stats.GetOverviewAsync(days, ct));
}

/// <summary>Audit trail of data changes (who changed what, when) — Admin only.</summary>
[Route("api/v{version:apiVersion}/admin/audit-logs"), Authorize(Policy = Policies.AdminOnly)]
public sealed class AdminAuditLogsController(IAdminAuditService audit) : ApiControllerBase
{
    /// <summary>Newest first; filter by entity, entity id, user, action and date range.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<AuditLogDto>>>> Get([FromQuery] AuditLogsQuery query, CancellationToken ct) =>
        Success(await audit.GetAsync(query, ct));

    /// <summary>Entity names present in the log (for the filter).</summary>
    [HttpGet("entities")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<string>>>> GetEntities(CancellationToken ct) =>
        Success(await audit.GetEntityNamesAsync(ct));
}
