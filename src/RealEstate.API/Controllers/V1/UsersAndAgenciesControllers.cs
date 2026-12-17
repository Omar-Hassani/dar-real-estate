using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RealEstate.API.Contracts;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Agencies;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Reports;
using RealEstate.Application.Features.Users;
using RealEstate.Domain.Enums;
using static RealEstate.API.Extensions.ServiceCollectionExtensions;

namespace RealEstate.API.Controllers.V1;

[Route("api/v{version:apiVersion}/users")]
public sealed class UsersController(IUserService users, IReportService reports) : ApiControllerBase
{
    /// <summary>My profile.</summary>
    [HttpGet("me"), Authorize]
    public async Task<ActionResult<ApiResponse<MyProfileDto>>> GetMe(CancellationToken ct) => Success(await users.GetMeAsync(ct));

    /// <summary>Update my profile (name, WhatsApp, language, country of residence, email).</summary>
    [HttpPut("me"), Authorize]
    public async Task<ActionResult<ApiResponse<MyProfileDto>>> UpdateMe(UpdateProfileRequest request, CancellationToken ct) =>
        Success(await users.UpdateMeAsync(request, ct), "User.ProfileUpdated");

    /// <summary>Upload my profile picture (cropped 400x400 WebP).</summary>
    [HttpPut("me/avatar"), Authorize, EnableRateLimiting(RateLimits.Upload)]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<UploadedFileDto>>> UpdateAvatar(IFormFile file, CancellationToken ct) =>
        Success(new UploadedFileDto(await users.UpdateAvatarAsync(ToUpload(file), ct)));

    /// <summary>Remove my profile picture.</summary>
    [HttpDelete("me/avatar"), Authorize]
    public async Task<ActionResult<ApiResponse<object>>> DeleteAvatar(CancellationToken ct)
    {
        await users.DeleteAvatarAsync(ct);
        return Success();
    }

    /// <summary>Public profile of an advertiser (no phone number — see POST /listings/{id}/contact).</summary>
    [HttpGet("{id:guid}"), AllowAnonymous]
    public async Task<ActionResult<ApiResponse<PublicProfileDto>>> GetPublicProfile(Guid id, CancellationToken ct) =>
        Success(await users.GetPublicProfileAsync(id, ct));

    /// <summary>Published listings of an advertiser.</summary>
    [HttpGet("{id:guid}/listings"), AllowAnonymous]
    public async Task<ActionResult<ApiResponse<PagedResult<ListingCardDto>>>> GetListings(Guid id, [FromQuery] PaginationParams paging, CancellationToken ct) =>
        Success(await users.GetUserListingsAsync(id, paging, ct));

    /// <summary>Report an advertiser.</summary>
    [HttpPost("{id:guid}/reports"), Authorize, EnableRateLimiting(RateLimits.Report)]
    public async Task<ActionResult<ApiResponse<ReportCreatedDto>>> Report(Guid id, CreateReportRequest request, CancellationToken ct) =>
        Success(await reports.ReportUserAsync(id, request, ct), "Report.Created");
}

[Route("api/v{version:apiVersion}/agencies")]
public sealed class AgenciesController(IAgencyService agencies) : ApiControllerBase
{
    /// <summary>Apply for an agency account (verification pending).</summary>
    [HttpPost, Authorize(Policy = Application.Common.Security.Policies.PhoneVerified)]
    public async Task<ActionResult<ApiResponse<AgencyDto>>> Create(AgencyUpsertRequest request, CancellationToken ct) =>
        Success(await agencies.CreateAsync(request, ct), "Agency.Created");

    /// <summary>My agency (owner).</summary>
    [HttpGet("me"), Authorize]
    public async Task<ActionResult<ApiResponse<AgencyDto>>> GetMine(CancellationToken ct) => Success(await agencies.GetMineAsync(ct));

    /// <summary>Update my agency. Changing the license number requires re-verification.</summary>
    [HttpPut("me"), Authorize]
    public async Task<ActionResult<ApiResponse<AgencyDto>>> UpdateMine(AgencyUpsertRequest request, CancellationToken ct) =>
        Success(await agencies.UpdateMineAsync(request, ct));

    /// <summary>Upload the agency logo.</summary>
    [HttpPut("me/logo"), Authorize, EnableRateLimiting(RateLimits.Upload)]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<UploadedFileDto>>> UpdateLogo(IFormFile file, CancellationToken ct) =>
        Success(new UploadedFileDto(await agencies.UpdateLogoAsync(ToUpload(file), ct)));

    /// <summary>Upload a verification document (PDF/JPG/PNG, max 10 MB) to private storage.</summary>
    [HttpPost("me/documents"), Authorize, EnableRateLimiting(RateLimits.Upload)]
    [RequestSizeLimit(10 * 1024 * 1024)]
    public async Task<ActionResult<ApiResponse<VerificationDocumentDto>>> UploadDocument(
        [FromForm] VerificationDocumentType documentType, IFormFile file, CancellationToken ct) =>
        Success(await agencies.UploadDocumentAsync(documentType, ToUpload(file), ct));

    /// <summary>Directory of verified agencies (optionally by governorate / name).</summary>
    [HttpGet, AllowAnonymous]
    public async Task<ActionResult<ApiResponse<PagedResult<AgencyCardDto>>>> List([FromQuery] AgenciesQuery query, CancellationToken ct) =>
        Success(await agencies.ListVerifiedAsync(query, ct));

    /// <summary>Public agency page.</summary>
    [HttpGet("{slug}"), AllowAnonymous]
    public async Task<ActionResult<ApiResponse<AgencyPublicDto>>> GetBySlug(string slug, CancellationToken ct) =>
        Success(await agencies.GetBySlugAsync(slug, ct));

    /// <summary>Published listings of an agency (featured first).</summary>
    [HttpGet("{slug}/listings"), AllowAnonymous]
    public async Task<ActionResult<ApiResponse<PagedResult<ListingCardDto>>>> GetListings(string slug, [FromQuery] PaginationParams paging, CancellationToken ct) =>
        Success(await agencies.GetListingsAsync(slug, paging, ct));
}
