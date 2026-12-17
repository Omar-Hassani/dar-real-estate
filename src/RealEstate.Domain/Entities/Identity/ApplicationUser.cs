using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Finance;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using Microsoft.AspNetCore.Identity;

namespace RealEstate.Domain.Entities.Identity;

/// <summary>
/// Identity user with Guid key. PhoneNumber (inherited) is the primary login identifier;
/// Email is optional. Soft-deletable, but WITHOUT a global query filter (see ApplicationUserConfiguration).
/// </summary>
public class ApplicationUser : IdentityUser<Guid>, IAuditableEntity, ISoftDeletable
{
    public string FullName { get; set; } = default!;
    public string? WhatsAppNumber { get; set; }
    public string? ProfileImageUrl { get; set; }
    public Language PreferredLanguage { get; set; } = Language.Arabic;
    public AccountType AccountType { get; set; } = AccountType.Individual;
    public VerificationStatus VerificationStatus { get; set; } = VerificationStatus.Unverified;

    /// <summary>ISO 3166-1 alpha-2 (e.g. "SY", "DE"). Identifies Syrians abroad for the viewing-request service.</summary>
    public string? CountryOfResidence { get; set; }

    /// <summary>Agent working for an agency (null for individuals).</summary>
    public Guid? AgencyId { get; set; }
    public Agency? Agency { get; set; }

    /// <summary>Denormalized from Reviews, recalculated when a review is approved.</summary>
    public decimal RatingAverage { get; set; }
    public int RatingCount { get; set; }

    public DateTime? LastLoginAt { get; set; }
    /// <summary>When the last realtime connection closed ("last seen"). "Online now" itself is kept in memory / Redis.</summary>
    public DateTime? LastSeenAt { get; set; }
    /// <summary>Privacy: others can see "online" / "last seen".</summary>
    public bool ShowOnlineStatus { get; set; } = true;

    // IAuditableEntity — CreatedAt is the registration date.
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public Guid? UpdatedBy { get; set; }

    // ISoftDeletable
    public bool IsDeleted { get; set; }
    public DateTime? DeletedAt { get; set; }
    public Guid? DeletedBy { get; set; }

    public ICollection<Listing> Listings { get; set; } = new List<Listing>();
    public ICollection<Favorite> Favorites { get; set; } = new List<Favorite>();
    public ICollection<SavedSearch> SavedSearches { get; set; } = new List<SavedSearch>();
    public ICollection<RefreshToken> RefreshTokens { get; set; } = new List<RefreshToken>();
    public ICollection<Notification> Notifications { get; set; } = new List<Notification>();
    public ICollection<UserSubscription> Subscriptions { get; set; } = new List<UserSubscription>();
}

public class ApplicationRole : IdentityRole<Guid>
{
    public ApplicationRole() { }
    public ApplicationRole(string roleName) : base(roleName) { }
}
