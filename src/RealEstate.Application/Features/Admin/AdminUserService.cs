using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Entities.Moderation;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Admin;

public interface IAdminUserService
{
    Task<PagedResult<AdminUserDto>> GetUsersAsync(AdminUsersQuery query, CancellationToken ct);
    Task<AdminUserDetailsDto> GetUserAsync(Guid id, CancellationToken ct);
    Task BanAsync(Guid id, BanUserRequest request, CancellationToken ct);
    Task UnbanAsync(Guid id, CancellationToken ct);
    Task SetRolesAsync(Guid id, SetRolesRequest request, CancellationToken ct);
}

public sealed class AdminUserService(
    IApplicationDbContext db,
    UserManager<ApplicationUser> userManager,
    IRefreshTokenService refreshTokens,
    ICurrentUserService currentUser,
    TimeProvider clock) : IAdminUserService
{
    public async Task<PagedResult<AdminUserDto>> GetUsersAsync(AdminUsersQuery query, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var q = db.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var term = query.Q.Trim();
            q = q.Where(u => u.FullName.Contains(term) || (u.PhoneNumber != null && u.PhoneNumber.Contains(term)) ||
                             (u.Email != null && u.Email.Contains(term)));
        }
        if (query.AccountType is { } type) q = q.Where(u => u.AccountType == type);
        if (query.IsBanned is { } banned)
            q = banned ? q.Where(u => u.LockoutEnd != null && u.LockoutEnd > now)
                       : q.Where(u => u.LockoutEnd == null || u.LockoutEnd <= now);

        return await q.OrderByDescending(u => u.CreatedAt)
            .Select(u => new AdminUserDto
            {
                Id = u.Id,
                FullName = u.FullName,
                PhoneNumber = u.PhoneNumber,
                Email = u.Email,
                AccountType = u.AccountType,
                VerificationStatus = u.VerificationStatus,
                IsBanned = u.LockoutEnd != null && u.LockoutEnd > now,
                BannedUntil = u.LockoutEnd,
                IsDeleted = u.IsDeleted,
                ListingsCount = u.Listings.Count(),
                CreatedAt = u.CreatedAt,
                LastLoginAt = u.LastLoginAt
            })
            .ToPagedResultAsync(query, ct);
    }

    public async Task<AdminUserDetailsDto> GetUserAsync(Guid id, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        var ar = Lang.IsArabic;
        var row = await db.Users.AsNoTracking().Where(u => u.Id == id)
            .Select(u => new
            {
                User = new AdminUserDto
                {
                    Id = u.Id, FullName = u.FullName, PhoneNumber = u.PhoneNumber, Email = u.Email, AccountType = u.AccountType,
                    VerificationStatus = u.VerificationStatus, IsBanned = u.LockoutEnd != null && u.LockoutEnd > now,
                    BannedUntil = u.LockoutEnd, IsDeleted = u.IsDeleted, ListingsCount = u.Listings.Count(),
                    CreatedAt = u.CreatedAt, LastLoginAt = u.LastLoginAt
                },
                u.CountryOfResidence,
                u.AgencyId,
                AgencyName = u.Agency != null ? (ar ? u.Agency.NameAr : u.Agency.NameEn) : null,
                Published = u.Listings.Count(l => l.Status == ListingStatus.Published)
            })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Entity.User", id);

        var entity = await userManager.FindByIdAsync(id.ToString());
        var roles = entity is null ? [] : await userManager.GetRolesAsync(entity);
        var reports = await db.Reports.CountAsync(r => r.ReportedUserId == id, ct);

        return new AdminUserDetailsDto
        {
            User = row.User, Roles = roles.ToList(), CountryOfResidence = row.CountryOfResidence,
            AgencyId = row.AgencyId, AgencyName = row.AgencyName, PublishedListings = row.Published, ReportsAgainst = reports
        };
    }

    /// <summary>Lockout + revoke sessions + take down live listings (with moderation log).</summary>
    public async Task BanAsync(Guid id, BanUserRequest request, CancellationToken ct)
    {
        var user = await GetTargetAsync(id);
        if (await userManager.IsInRoleAsync(user, Roles.Admin)) throw new ForbiddenException();

        await userManager.SetLockoutEnabledAsync(user, true);
        await userManager.SetLockoutEndDateAsync(user, request.Until is { } until
            ? new DateTimeOffset(DateTime.SpecifyKind(until, DateTimeKind.Utc))
            : DateTimeOffset.MaxValue);
        await userManager.UpdateSecurityStampAsync(user);
        await refreshTokens.RevokeAllAsync(user.Id, ct);

        var live = await db.Listings.Where(x => x.OwnerId == id && x.Status == ListingStatus.Published).ToListAsync(ct);
        foreach (var listing in live)
        {
            listing.Unpublish();
            db.ListingModerationLogs.Add(new ListingModerationLog
            {
                ListingId = listing.Id, ReviewerId = currentUser.UserId, FromStatus = ListingStatus.Published,
                ToStatus = listing.Status, Decision = ModerationDecision.Unpublished,
                Reason = request.Reason, InternalNote = "Owner banned"
            });
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task UnbanAsync(Guid id, CancellationToken ct)
    {
        var user = await GetTargetAsync(id);
        await userManager.SetLockoutEndDateAsync(user, null);
        await userManager.ResetAccessFailedCountAsync(user);
    }

    public async Task SetRolesAsync(Guid id, SetRolesRequest request, CancellationToken ct)
    {
        var invalid = request.Roles.FirstOrDefault(r => !Roles.All.Contains(r));
        if (invalid is not null) throw new BusinessRuleException("Admin.InvalidRole", invalid);

        var user = await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("Entity.User", id);
        var desired = request.Roles.Append(Roles.User).Distinct().ToList(); // everyone keeps the base role

        if (user.Id == currentUser.UserId && !desired.Contains(Roles.Admin))
            throw new BusinessRuleException("Admin.CannotModifySelf");

        var current = await userManager.GetRolesAsync(user);
        await userManager.RemoveFromRolesAsync(user, current.Except(desired));
        await userManager.AddToRolesAsync(user, desired.Except(current));
        await userManager.UpdateSecurityStampAsync(user);

        if (desired.Contains(Roles.Admin)) user.AccountType = AccountType.Admin;
        else if (user.AccountType == AccountType.Admin) user.AccountType = AccountType.Individual;
        await userManager.UpdateAsync(user);
    }

    private async Task<ApplicationUser> GetTargetAsync(Guid id)
    {
        if (id == currentUser.UserId) throw new BusinessRuleException("Admin.CannotModifySelf");
        return await userManager.FindByIdAsync(id.ToString()) ?? throw new NotFoundException("Entity.User", id);
    }
}
