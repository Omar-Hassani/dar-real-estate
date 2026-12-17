using FluentValidation;
using Microsoft.EntityFrameworkCore;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Entities.Moderation;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Reports;

public sealed record CreateReportRequest(int ReasonId, string? Details);

public sealed record ReportCreatedDto(Guid ReportId);

public sealed class CreateReportRequestValidator : AbstractValidator<CreateReportRequest>
{
    public CreateReportRequestValidator()
    {
        RuleFor(x => x.ReasonId).GreaterThan(0);
        RuleFor(x => x.Details).MaximumLength(2000);
    }
}

public interface IReportService
{
    Task<ReportCreatedDto> ReportListingAsync(Guid listingId, CreateReportRequest request, CancellationToken ct);
    Task<ReportCreatedDto> ReportUserAsync(Guid userId, CreateReportRequest request, CancellationToken ct);
}

public sealed class ReportService(IApplicationDbContext db, ICurrentUserService currentUser) : IReportService
{
    private static readonly ReportStatus[] OpenStatuses = [ReportStatus.Open, ReportStatus.UnderReview];

    public async Task<ReportCreatedDto> ReportListingAsync(Guid listingId, CreateReportRequest request, CancellationToken ct)
    {
        var reporterId = currentUser.RequireUserId();
        var ownerId = await db.Listings.AsNoTracking().Where(x => x.Id == listingId).Select(x => (Guid?)x.OwnerId).FirstOrDefaultAsync(ct)
                      ?? throw new NotFoundException("Entity.Listing", listingId);
        if (ownerId == reporterId) throw new BusinessRuleException("Report.CannotReportSelf");

        await EnsureReasonAsync(request.ReasonId, forListing: true, ct);
        if (await db.Reports.AnyAsync(r => r.ReporterId == reporterId && r.ListingId == listingId && OpenStatuses.Contains(r.Status), ct))
            throw new ConflictException("Report.Duplicate");

        return await SaveAsync(new Report { ReporterId = reporterId, ListingId = listingId, ReportedUserId = ownerId }, request, ct);
    }

    public async Task<ReportCreatedDto> ReportUserAsync(Guid userId, CreateReportRequest request, CancellationToken ct)
    {
        var reporterId = currentUser.RequireUserId();
        if (userId == reporterId) throw new BusinessRuleException("Report.CannotReportSelf");
        if (!await db.Users.AnyAsync(u => u.Id == userId && !u.IsDeleted, ct)) throw new NotFoundException("Entity.User", userId);

        await EnsureReasonAsync(request.ReasonId, forListing: false, ct);
        if (await db.Reports.AnyAsync(r => r.ReporterId == reporterId && r.ReportedUserId == userId && r.ListingId == null &&
                                           OpenStatuses.Contains(r.Status), ct))
            throw new ConflictException("Report.Duplicate");

        return await SaveAsync(new Report { ReporterId = reporterId, ReportedUserId = userId }, request, ct);
    }

    private async Task EnsureReasonAsync(int reasonId, bool forListing, CancellationToken ct)
    {
        var reason = await db.ReportReasons.AsNoTracking().FirstOrDefaultAsync(r => r.Id == reasonId && r.IsActive, ct)
                     ?? throw new NotFoundException("Entity.ReportReason", reasonId);
        if (forListing ? !reason.AppliesToListing : !reason.AppliesToUser)
            throw new BusinessRuleException("Report.InvalidReason");
    }

    private async Task<ReportCreatedDto> SaveAsync(Report report, CreateReportRequest request, CancellationToken ct)
    {
        report.ReasonId = request.ReasonId;
        report.Details = request.Details?.Trim();
        report.Status = ReportStatus.Open;
        db.Reports.Add(report);
        await db.SaveChangesAsync(ct);
        return new ReportCreatedDto(report.Id);
    }
}
