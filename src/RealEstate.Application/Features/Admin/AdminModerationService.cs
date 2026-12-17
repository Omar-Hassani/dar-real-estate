using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Jobs;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Notifications;
using RealEstate.Application.Features.Notifications;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Entities.Moderation;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Admin;

public interface IAdminModerationService
{
    Task<PagedResult<ModerationItemDto>> GetPendingAsync(PendingListingsQuery query, CancellationToken ct);
    Task<AdminListingDto> GetListingAsync(Guid id, CancellationToken ct);
    Task ApproveAsync(Guid id, ApproveListingRequest request, CancellationToken ct);
    Task RejectAsync(Guid id, RejectListingRequest request, CancellationToken ct);
    Task UnpublishAsync(Guid id, UnpublishListingRequest request, CancellationToken ct);
    Task<PagedResult<AdminReportDto>> GetReportsAsync(AdminReportsQuery query, CancellationToken ct);
    Task HandleReportAsync(Guid id, HandleReportRequest request, CancellationToken ct);
}

public sealed class AdminModerationService(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    INotificationWriter notifications,
    IExchangeRateService rates,
    IBackgroundJobQueue jobs,
    IOptions<ListingOptions> options,
    TimeProvider clock) : IAdminModerationService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<PagedResult<ModerationItemDto>> GetPendingAsync(PendingListingsQuery query, CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        var q = db.Listings.AsNoTracking().Where(x => x.Status == ListingStatus.PendingReview);
        if (query.MinRisk is { } risk) q = q.Where(x => x.FraudRiskLevel >= risk);

        // UpdatedAt = when it (re)entered the queue; served by IX_Listings_Status_CreatedAt.
        q = query.NewestFirst
            ? q.OrderByDescending(x => x.UpdatedAt ?? x.CreatedAt)
            : q.OrderBy(x => x.UpdatedAt ?? x.CreatedAt);

        return await q.Select(x => new ModerationItemDto
        {
            Id = x.Id,
            ReferenceNumber = x.ReferenceNumber,
            Title = ar ? x.TitleAr ?? x.TitleEn : x.TitleEn ?? x.TitleAr,
            ThumbnailUrl = x.Media.Where(m => m.IsPrimary).Select(m => m.ThumbnailUrl).FirstOrDefault(),
            PropertyType = ar ? x.PropertyType.NameAr : x.PropertyType.NameEn,
            OfferType = x.OfferType,
            Price = x.Price,
            Currency = x.Currency.Code,
            City = ar ? x.City.NameAr : x.City.NameEn,
            OwnerId = x.OwnerId,
            OwnerName = x.Owner.FullName,
            OwnerVerified = x.Owner.VerificationStatus == VerificationStatus.Verified,
            OwnerRejectedCount = x.Owner.Listings.Count(l => l.Status == ListingStatus.Rejected),
            FraudRiskLevel = x.FraudRiskLevel,
            HasDuplicateImages = x.FraudChecks.Any(f => f.DuplicateOfListingId != null),
            PhotoCount = x.Media.Count(),
            SubmittedAt = x.UpdatedAt ?? x.CreatedAt
        }).ToPagedResultAsync(query, ct);
    }

    public async Task<AdminListingDto> GetListingAsync(Guid id, CancellationToken ct)
    {
        // Staff can open deleted listings too.
        var details = await db.Listings.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == id)
            .Select(ListingProjections.Details(Lang.IsArabic, Now))
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Entity.Listing", id);
        ListingProjections.FillSyp(details.Price, await rates.GetUsdToSypRateAsync(ct));

        var raw = await db.Listings.AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == id)
            .Select(x => new { x.TitleAr, x.TitleEn, x.DescriptionAr, x.DescriptionEn, x.IsDeleted, x.Owner.PhoneNumber })
            .FirstAsync(ct);

        var history = await db.ListingModerationLogs.AsNoTracking()
            .Where(m => m.ListingId == id)
            .OrderByDescending(m => m.CreatedAt)
            .Select(m => new ModerationLogDto(m.CreatedAt, m.Reviewer != null ? m.Reviewer.FullName : null,
                m.FromStatus, m.ToStatus, m.Decision, m.Reason, m.InternalNote))
            .ToListAsync(ct);

        var openReports = await db.Reports.CountAsync(r => r.ListingId == id &&
            (r.Status == ReportStatus.Open || r.Status == ReportStatus.UnderReview), ct);

        return new AdminListingDto
        {
            Listing = details, TitleAr = raw.TitleAr, TitleEn = raw.TitleEn, DescriptionAr = raw.DescriptionAr,
            DescriptionEn = raw.DescriptionEn, IsDeleted = raw.IsDeleted, OwnerPhone = raw.PhoneNumber,
            History = history, OpenReports = openReports
        };
    }

    public async Task ApproveAsync(Guid id, ApproveListingRequest request, CancellationToken ct)
    {
        var listing = await LoadAsync(id, ct);
        var from = listing.Status;
        listing.Approve(Now, options.Value.DurationDays);

        Log(listing, from, ModerationDecision.Approved, null, request.Note);
        await notifications.AddAsync(new NotificationMessage(listing.OwnerId, NotificationType.ListingApproved,
            "Notification.ListingApproved.Title", "Notification.ListingApproved.Body")
        {
            BodyArgs = [listing.ReferenceNumber],
            LinkPath = $"/listings/{listing.ReferenceNumber}-{listing.Slug}",
            Data = new { listingId = listing.Id }
        }, ct);
        await db.SaveChangesAsync(ct);

        // After the commit: the matcher must see the listing as published.
        jobs.ListingPublished(listing.Id);
    }

    public async Task RejectAsync(Guid id, RejectListingRequest request, CancellationToken ct)
    {
        var listing = await LoadAsync(id, ct);
        var from = listing.Status;
        listing.Reject();

        Log(listing, from, ModerationDecision.Rejected, request.Reason, request.InternalNote);
        await notifications.AddAsync(new NotificationMessage(listing.OwnerId, NotificationType.ListingRejected,
            "Notification.ListingRejected.Title", "Notification.ListingRejected.Body")
        {
            BodyArgs = [listing.ReferenceNumber, request.Reason],
            LinkPath = "/dashboard/listings",
            Data = new { listingId = listing.Id }
        }, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task UnpublishAsync(Guid id, UnpublishListingRequest request, CancellationToken ct)
    {
        var listing = await LoadAsync(id, ct);
        var from = listing.Status;
        listing.Unpublish();

        Log(listing, from, ModerationDecision.Unpublished, request.Reason, null);
        await notifications.AddAsync(new NotificationMessage(listing.OwnerId, NotificationType.ListingRejected,
            "Notification.ListingRejected.Title", "Notification.ListingRejected.Body")
        {
            BodyArgs = [listing.ReferenceNumber, request.Reason],
            LinkPath = "/dashboard/listings",
            Data = new { listingId = listing.Id }
        }, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task<PagedResult<AdminReportDto>> GetReportsAsync(AdminReportsQuery query, CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        var q = db.Reports.AsNoTracking();
        if (query.Status is { } status) q = q.Where(r => r.Status == status);

        return await q.OrderBy(r => r.Status).ThenByDescending(r => r.CreatedAt)
            .Select(r => new AdminReportDto
            {
                Id = r.Id,
                Reason = ar ? r.Reason.NameAr : r.Reason.NameEn,
                Details = r.Details,
                Status = r.Status,
                ActionTaken = r.ActionTaken,
                AdminNote = r.AdminNote,
                ReporterId = r.ReporterId,
                ReporterName = r.Reporter.FullName,
                ListingId = r.ListingId,
                ListingReference = r.Listing != null ? r.Listing.ReferenceNumber : null,
                ListingTitle = r.Listing != null ? (ar ? r.Listing.TitleAr ?? r.Listing.TitleEn : r.Listing.TitleEn ?? r.Listing.TitleAr) : null,
                ReportedUserId = r.ReportedUserId,
                ReportedUserName = r.ReportedUser != null ? r.ReportedUser.FullName : null,
                CreatedAt = r.CreatedAt,
                HandledAt = r.HandledAt
            })
            .ToPagedResultAsync(query, ct);
    }

    public async Task HandleReportAsync(Guid id, HandleReportRequest request, CancellationToken ct)
    {
        var report = await db.Reports.FirstOrDefaultAsync(r => r.Id == id, ct) ?? throw new NotFoundException("Entity.Report", id);
        report.Status = request.Status;
        report.ActionTaken = request.ActionTaken;
        report.AdminNote = request.AdminNote?.Trim();
        report.HandledById = currentUser.RequireUserId();
        report.HandledAt = Now;

        // "Remove listing" action takes the listing down in the same operation.
        if (request.ActionTaken == ReportAction.ListingRemoved && report.ListingId is { } listingId)
        {
            var listing = await db.Listings.FirstOrDefaultAsync(x => x.Id == listingId, ct);
            if (listing is { Status: ListingStatus.Published })
            {
                listing.Unpublish();
                Log(listing, ListingStatus.Published, ModerationDecision.Unpublished, request.AdminNote, $"Report {id}");
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private async Task<Listing> LoadAsync(Guid id, CancellationToken ct) =>
        await db.Listings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Entity.Listing", id);

    private void Log(Listing listing, ListingStatus from, ModerationDecision decision, string? reason, string? note) =>
        db.ListingModerationLogs.Add(new ListingModerationLog
        {
            ListingId = listing.Id,
            ReviewerId = currentUser.UserId,
            FromStatus = from,
            ToStatus = listing.Status,
            Decision = decision,
            Reason = reason?.Trim(),
            InternalNote = note?.Trim()
        });
}
