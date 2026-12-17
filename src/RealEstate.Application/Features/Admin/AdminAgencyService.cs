using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Notifications;
using RealEstate.Application.Features.Notifications;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Admin;

public interface IAdminAgencyService
{
    Task<PagedResult<AdminAgencyDto>> GetAgenciesAsync(AdminAgenciesQuery query, CancellationToken ct);
    Task<AdminAgencyDetailsDto> GetAgencyAsync(Guid id, CancellationToken ct);
    Task<DocumentFile> GetDocumentAsync(Guid agencyId, Guid documentId, CancellationToken ct);
    Task VerifyAsync(Guid id, VerifyAgencyRequest request, CancellationToken ct);
    Task RejectAsync(Guid id, RejectAgencyRequest request, CancellationToken ct);
}

public sealed class AdminAgencyService(
    IApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    IFileStorage storage,
    INotificationWriter notifications,
    ICurrentUserService currentUser,
    TimeProvider clock) : IAdminAgencyService
{
    public async Task<PagedResult<AdminAgencyDto>> GetAgenciesAsync(AdminAgenciesQuery query, CancellationToken ct)
    {
        var q = db.Agencies.AsNoTracking();
        if (query.VerificationStatus is { } status) q = q.Where(a => a.VerificationStatus == status);
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var term = query.Q.Trim();
            q = q.Where(a => a.NameAr.Contains(term) || a.NameEn.Contains(term) || (a.LicenseNumber != null && a.LicenseNumber.Contains(term)));
        }

        return await q.OrderBy(a => a.VerificationStatus).ThenBy(a => a.CreatedAt)
            .Select(Projection(Lang.IsArabic))
            .ToPagedResultAsync(query, ct);
    }

    public async Task<AdminAgencyDetailsDto> GetAgencyAsync(Guid id, CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        var agency = await db.Agencies.AsNoTracking().Where(a => a.Id == id).Select(Projection(ar)).FirstOrDefaultAsync(ct)
                     ?? throw new NotFoundException("Entity.Agency", id);

        var extra = await db.Agencies.AsNoTracking().Where(a => a.Id == id)
            .Select(a => new { a.PhoneNumber, a.Email, a.AddressDetails, Agents = a.Agents.Count })
            .FirstAsync(ct);

        var documents = await db.VerificationDocuments.AsNoTracking()
            .Where(d => d.AgencyId == id).OrderByDescending(d => d.CreatedAt)
            .Select(d => new AdminDocumentDto(d.Id, d.DocumentType, d.Status, d.CreatedAt,
                "/api/v1/admin/agencies/" + id + "/documents/" + d.Id))
            .ToListAsync(ct);

        return new AdminAgencyDetailsDto
        {
            Agency = agency, PhoneNumber = extra.PhoneNumber, Email = extra.Email, AddressDetails = extra.AddressDetails,
            Documents = documents, AgentsCount = extra.Agents
        };
    }

    /// <summary>Documents live in private storage and are streamed only through this staff-only call.</summary>
    public async Task<DocumentFile> GetDocumentAsync(Guid agencyId, Guid documentId, CancellationToken ct)
    {
        var doc = await db.VerificationDocuments.AsNoTracking()
                      .FirstOrDefaultAsync(d => d.Id == documentId && d.AgencyId == agencyId, ct)
                  ?? throw new NotFoundException("Entity.Document", documentId);

        var stream = await storage.OpenReadAsync(doc.FileKey, StorageVisibility.Private, ct)
                     ?? throw new NotFoundException("Entity.Document", documentId);

        var extension = Path.GetExtension(doc.FileKey).TrimStart('.');
        var contentType = extension switch { "pdf" => "application/pdf", "png" => "image/png", "webp" => "image/webp", _ => "image/jpeg" };
        return new DocumentFile(stream, contentType, $"{doc.DocumentType}-{doc.Id:N}.{extension}");
    }

    public async Task VerifyAsync(Guid id, VerifyAgencyRequest request, CancellationToken ct)
    {
        var agency = await db.Agencies.Include(a => a.Agents).FirstOrDefaultAsync(a => a.Id == id, ct)
                     ?? throw new NotFoundException("Entity.Agency", id);
        var now = clock.GetUtcNow().UtcDateTime;

        agency.VerificationStatus = VerificationStatus.Verified;
        agency.VerifiedAt = now;

        var documents = await db.VerificationDocuments.Where(d => d.AgencyId == id && d.Status == VerificationStatus.Pending).ToListAsync(ct);
        foreach (var d in documents)
        {
            d.Status = VerificationStatus.Verified;
            d.ReviewedById = currentUser.UserId;
            d.ReviewedAt = now;
            d.ReviewNote = request.Note;
        }

        // Owner + agents get the Agency role; the owner's account becomes an agency account.
        foreach (var agent in agency.Agents)
        {
            if (agent.Id == agency.OwnerId) agent.AccountType = AccountType.Agency;
            if (!await userManager.IsInRoleAsync(agent, Roles.Agency))
                await userManager.AddToRoleAsync(agent, Roles.Agency);
        }

        // Existing listings of the agents are attached to the agency page.
        var agentIds = agency.Agents.Select(a => a.Id).ToList();
        var listings = await db.Listings.Where(x => agentIds.Contains(x.OwnerId) && x.AgencyId == null).ToListAsync(ct);
        foreach (var l in listings) l.AgencyId = agency.Id;

        await notifications.AddAsync(new NotificationMessage(agency.OwnerId, NotificationType.VerificationUpdate,
            "Notification.AgencyVerified.Title", "Notification.AgencyVerified.Body")
        {
            BodyArgs = [new BilingualText(agency.NameAr, agency.NameEn)],
            LinkPath = "/dashboard/agency",
            Data = new { agencyId = agency.Id }
        }, ct);
        await db.SaveChangesAsync(ct);
    }

    public async Task RejectAsync(Guid id, RejectAgencyRequest request, CancellationToken ct)
    {
        var agency = await db.Agencies.FirstOrDefaultAsync(a => a.Id == id, ct) ?? throw new NotFoundException("Entity.Agency", id);
        var now = clock.GetUtcNow().UtcDateTime;
        agency.VerificationStatus = VerificationStatus.Rejected;

        var documents = await db.VerificationDocuments.Where(d => d.AgencyId == id && d.Status == VerificationStatus.Pending).ToListAsync(ct);
        foreach (var d in documents)
        {
            d.Status = VerificationStatus.Rejected;
            d.ReviewedById = currentUser.UserId;
            d.ReviewedAt = now;
            d.ReviewNote = request.Reason;
        }

        await notifications.AddAsync(new NotificationMessage(agency.OwnerId, NotificationType.VerificationUpdate,
            "Notification.AgencyRejected.Title", "Notification.AgencyRejected.Body")
        {
            BodyArgs = [request.Reason],
            LinkPath = "/dashboard/agency",
            Data = new { agencyId = agency.Id }
        }, ct);
        await db.SaveChangesAsync(ct);
    }

    private static System.Linq.Expressions.Expression<Func<Agency, AdminAgencyDto>> Projection(bool ar) => a => new AdminAgencyDto
    {
        Id = a.Id,
        NameAr = a.NameAr,
        NameEn = a.NameEn,
        LicenseNumber = a.LicenseNumber,
        VerificationStatus = a.VerificationStatus,
        OwnerName = a.Owner.FullName,
        OwnerPhone = a.Owner.PhoneNumber,
        Governorate = ar ? a.Governorate.NameAr : a.Governorate.NameEn,
        DocumentsCount = a.Documents.Count,
        CreatedAt = a.CreatedAt
    };
}
