using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using RealEstate.API.Contracts;
using RealEstate.API.Realtime;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Security;
using RealEstate.Application.Features.Listings;
using RealEstate.Infrastructure.Jobs;

namespace RealEstate.API.Controllers.V1.Admin;

public sealed record JobsDashboardSessionDto(string Url, DateTime ExpiresAt);

/// <summary>Background jobs (Hangfire) — admins only.</summary>
[Route("api/v{version:apiVersion}/admin/jobs"), Authorize(Policy = Policies.AdminOnly)]
public sealed class AdminJobsController(
    JobsDashboardSession session,
    ICurrentUserService currentUser,
    IOptions<JobOptions> jobs) : ApiControllerBase
{
    /// <summary>
    /// Sets a 15-minute HttpOnly cookie valid only under /hangfire and returns the dashboard URL to open.
    /// Call it with credentials (the cookie belongs to the API origin).
    /// </summary>
    [HttpPost("dashboard-session")]
    public ActionResult<ApiResponse<JobsDashboardSessionDto>> DashboardSession()
    {
        if (!jobs.Value.Enabled) throw new BusinessRuleException("Jobs.Disabled");

        var expires = session.Issue(Response, currentUser.RequireUserId(), Request.IsHttps);
        var url = $"{Request.Scheme}://{Request.Host}{Request.PathBase}{JobsDashboardSession.Path}";
        return Success(new JobsDashboardSessionDto(url, expires));
    }
}
