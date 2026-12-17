using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Listings;

namespace RealEstate.Application.Features.Listings;

/// <summary>
/// Resource-based authorization rules for listings ("only the owner edits, staff moderates").
/// Kept in the Application layer so every entry point (API, jobs, tests) enforces the same rules.
/// </summary>
public static class ListingAccess
{
    public static bool IsStaff(this ICurrentUserService user) => user.IsInRole(Roles.Admin) || user.IsInRole(Roles.Moderator);

    public static bool IsOwner(this ICurrentUserService user, Listing listing) => user.UserId == listing.OwnerId;

    public static Guid RequireUserId(this ICurrentUserService user) => user.UserId ?? throw new UnauthorizedException();

    /// <summary>Edit / submit / media / status: owner only.</summary>
    public static void EnsureCanManage(this ICurrentUserService user, Listing listing)
    {
        user.RequireUserId();
        if (!user.IsOwner(listing)) throw new ForbiddenException();
    }

    /// <summary>Delete: owner or staff.</summary>
    public static void EnsureCanDelete(this ICurrentUserService user, Listing listing)
    {
        user.RequireUserId();
        if (!user.IsOwner(listing) && !user.IsStaff()) throw new ForbiddenException();
    }
}
