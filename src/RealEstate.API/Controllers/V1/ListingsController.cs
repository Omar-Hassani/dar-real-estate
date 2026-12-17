using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RealEstate.API.Contracts;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Common.Security;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.Media;
using RealEstate.Application.Features.Reports;
using RealEstate.Domain.Enums;
using static RealEstate.API.Extensions.ServiceCollectionExtensions;

namespace RealEstate.API.Controllers.V1;

/// <summary>
/// Listing lifecycle: create draft → upload photos → submit for review → (approved) published → sold/rented/expired → renew.
/// Ownership rules (only the owner manages) are enforced in the service layer.
/// </summary>
[Route("api/v{version:apiVersion}/listings")]
public sealed class ListingsController(IListingService listings, IReportService reports) : ApiControllerBase
{
    /// <summary>Create a listing as a draft (requires a verified phone).</summary>
    [HttpPost]
    [Authorize(Policy = Policies.PhoneVerified), EnableRateLimiting(RateLimits.ListingCreate)]
    [ProducesResponseType(typeof(ApiResponse<ListingEditDto>), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<ListingEditDto>>> Create(ListingUpsertRequest request, CancellationToken ct)
    {
        var listing = await listings.CreateAsync(request, ct);
        return Created(nameof(GetForEdit), new { id = listing.Id, version = "1" }, listing, "Listing.Created");
    }

    /// <summary>Update a listing. Editing text/type/size/location of a published listing sends it back to review.</summary>
    [HttpPut("{id:guid}"), Authorize]
    [ProducesResponseType(typeof(ApiResponse<ListingEditDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<ApiResponse<ListingEditDto>>> Update(Guid id, ListingUpsertRequest request, CancellationToken ct)
    {
        var (listing, sentToReview) = await listings.UpdateAsync(id, request, ct);
        return Success(listing, sentToReview ? "Listing.UpdatedNeedsReview" : "Listing.Updated");
    }

    /// <summary>Raw listing (both languages, ids) for the owner's edit form.</summary>
    [HttpGet("{id:guid}/edit"), Authorize]
    public async Task<ActionResult<ApiResponse<ListingEditDto>>> GetForEdit(Guid id, CancellationToken ct) =>
        Success(await listings.GetForEditAsync(id, ct));

    /// <summary>Delete (soft) — owner or staff.</summary>
    [HttpDelete("{id:guid}"), Authorize]
    public async Task<ActionResult<ApiResponse<object>>> Delete(Guid id, CancellationToken ct)
    {
        await listings.DeleteAsync(id, ct);
        return Success("Listing.Deleted");
    }

    /// <summary>Submit a draft / rejected listing for moderation (needs at least one photo; quota applies).</summary>
    [HttpPost("{id:guid}/submit"), Authorize(Policy = Policies.PhoneVerified)]
    public async Task<ActionResult<ApiResponse<ListingStatusDto>>> Submit(Guid id, CancellationToken ct) =>
        Success(await listings.SubmitAsync(id, ct), "Listing.Submitted");

    /// <summary>Mark as Sold (sale listings) or Rented (rental listings).</summary>
    [HttpPatch("{id:guid}/status"), Authorize]
    public async Task<ActionResult<ApiResponse<ListingStatusDto>>> ChangeStatus(Guid id, ChangeListingStatusRequest request, CancellationToken ct) =>
        Success(await listings.ChangeStatusAsync(id, request.Status, ct), "Listing.StatusChanged");

    /// <summary>Renew: extends expiry (published within 7 days of expiry, expired, or rented again).</summary>
    [HttpPost("{id:guid}/renew"), Authorize]
    public async Task<ActionResult<ApiResponse<ListingStatusDto>>> Renew(Guid id, CancellationToken ct) =>
        Success(await listings.RenewAsync(id, ct), "Listing.Renewed");

    /// <summary>Listing details (counts a view). Non-published listings are visible to the owner and staff only.</summary>
    [HttpGet("{id:guid}"), AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<ListingDetailsDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApiResponse<ListingDetailsDto>>> GetById(Guid id, CancellationToken ct) =>
        Success(await listings.GetByIdAsync(id, ct));

    /// <summary>Details by SEO slug "{referenceNumber}-{text}" (e.g. 100245-shqa-llbya-fy-almzza).</summary>
    [HttpGet("slug/{slug}"), AllowAnonymous]
    public async Task<ActionResult<ApiResponse<ListingDetailsDto>>> GetBySlug(string slug, CancellationToken ct) =>
        Success(await listings.GetBySlugAsync(slug, ct));

    /// <summary>My listings (optionally by status) with stats and rejection reason.</summary>
    [HttpGet("mine"), Authorize]
    public async Task<ActionResult<ApiResponse<PagedResult<MyListingDto>>>> GetMine(
        [FromQuery] ListingStatus? status, [FromQuery] PaginationParams paging, CancellationToken ct) =>
        Success(await listings.GetMineAsync(status, paging, ct));

    /// <summary>Counts per status + active-listings limit (dashboard tabs).</summary>
    [HttpGet("mine/summary"), Authorize]
    public async Task<ActionResult<ApiResponse<MyListingsSummaryDto>>> GetMySummary(CancellationToken ct) =>
        Success(await listings.GetMySummaryAsync(ct));

    /// <summary>Similar listings: same city, type and offer, price within ±25%.</summary>
    [HttpGet("{id:guid}/similar"), AllowAnonymous]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<ListingCardDto>>>> GetSimilar(Guid id, [FromQuery] int take = 8, CancellationToken ct = default) =>
        Success(await listings.GetSimilarAsync(id, take, ct));

    /// <summary>Reveal the advertiser's phone / WhatsApp (signed-in users only; counted as a contact).</summary>
    [HttpPost("{id:guid}/contact"), Authorize, EnableRateLimiting(RateLimits.Report)]
    public async Task<ActionResult<ApiResponse<ContactInfoDto>>> RevealContact(Guid id, RevealContactRequest request, CancellationToken ct) =>
        Success(await listings.RevealContactAsync(id, request.Channel, ct));

    /// <summary>Report a listing.</summary>
    [HttpPost("{id:guid}/reports"), Authorize, EnableRateLimiting(RateLimits.Report)]
    public async Task<ActionResult<ApiResponse<ReportCreatedDto>>> Report(Guid id, CreateReportRequest request, CancellationToken ct) =>
        Success(await reports.ReportListingAsync(id, request, ct), "Report.Created");
}

/// <summary>Listing photos: upload (WebP + thumbnail + perceptual hash), reorder, set primary, delete. Owner only.</summary>
[Route("api/v{version:apiVersion}/listings/{listingId:guid}/media"), Authorize]
public sealed class ListingMediaController(IMediaService media) : ApiControllerBase
{
    /// <summary>Upload up to 20 images (10 MB each). Invalid files are reported per file; the others are saved.</summary>
    [HttpPost, EnableRateLimiting(RateLimits.Upload)]
    [RequestSizeLimit(220 * 1024 * 1024)]
    [RequestFormLimits(MultipartBodyLengthLimit = 220 * 1024 * 1024)]
    [ProducesResponseType(typeof(ApiResponse<UploadMediaResult>), StatusCodes.Status200OK)]
    public async Task<ActionResult<ApiResponse<UploadMediaResult>>> Upload(Guid listingId, IFormFileCollection files, CancellationToken ct)
    {
        var uploads = files.Select(ToUpload).ToList();
        try
        {
            var result = await media.UploadAsync(listingId, uploads, ct);
            return Success(result, result.SentToReview ? "Listing.UpdatedNeedsReview" : "Media.Uploaded");
        }
        finally
        {
            foreach (var u in uploads) await u.Content.DisposeAsync();
        }
    }

    /// <summary>New order: every image id of the listing exactly once.</summary>
    [HttpPut("order")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MediaDto>>>> Reorder(Guid listingId, ReorderMediaRequest request, CancellationToken ct) =>
        Success(await media.ReorderAsync(listingId, request.MediaIds, ct));

    /// <summary>Set the primary (cover) image.</summary>
    [HttpPut("{mediaId:guid}/primary")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<MediaDto>>>> SetPrimary(Guid listingId, Guid mediaId, CancellationToken ct) =>
        Success(await media.SetPrimaryAsync(listingId, mediaId, ct));

    /// <summary>Delete an image (the next one becomes primary if needed).</summary>
    [HttpDelete("{mediaId:guid}")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(Guid listingId, Guid mediaId, CancellationToken ct)
    {
        await media.DeleteAsync(listingId, mediaId, ct);
        return Success("Media.Deleted");
    }
}
