using Microsoft.EntityFrameworkCore;
using RealEstate.Domain.Entities.Auditing;
using RealEstate.Domain.Entities.Finance;
using RealEstate.Domain.Entities.Geography;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Entities.Intelligence;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Entities.Lookups;
using RealEstate.Domain.Entities.Moderation;

namespace RealEstate.Application.Common.Interfaces;

/// <summary>
/// Abstraction over the EF Core context. EF Core already implements Repository (DbSet) and Unit of Work
/// (SaveChangesAsync), so no generic repository is added on top: services keep full IQueryable power
/// (projections, AsNoTracking, spatial functions) and SaveChangesAsync commits one business operation.
/// </summary>
public interface IApplicationDbContext
{
    DbSet<ApplicationUser> Users { get; }
    DbSet<Agency> Agencies { get; }
    DbSet<VerificationDocument> VerificationDocuments { get; }
    DbSet<RefreshToken> RefreshTokens { get; }
    DbSet<OtpCode> OtpCodes { get; }

    DbSet<Governorate> Governorates { get; }
    DbSet<City> Cities { get; }
    DbSet<Neighborhood> Neighborhoods { get; }

    DbSet<PropertyType> PropertyTypes { get; }
    DbSet<Amenity> Amenities { get; }
    DbSet<OwnershipType> OwnershipTypes { get; }
    DbSet<ReportReason> ReportReasons { get; }
    DbSet<PaymentMethod> PaymentMethods { get; }
    DbSet<Currency> Currencies { get; }

    DbSet<Listing> Listings { get; }
    DbSet<ListingMedia> ListingMedia { get; }
    DbSet<ListingAmenity> ListingAmenities { get; }

    DbSet<ExchangeRate> ExchangeRates { get; }
    DbSet<SubscriptionPlan> SubscriptionPlans { get; }
    DbSet<UserSubscription> UserSubscriptions { get; }

    DbSet<Favorite> Favorites { get; }
    DbSet<SavedSearch> SavedSearches { get; }
    DbSet<Conversation> Conversations { get; }
    DbSet<Message> Messages { get; }
    DbSet<Notification> Notifications { get; }
    DbSet<NotificationDelivery> NotificationDeliveries { get; }
    DbSet<NotificationPreference> NotificationPreferences { get; }
    DbSet<UserNotificationSettings> UserNotificationSettings { get; }
    DbSet<PushSubscription> PushSubscriptions { get; }
    DbSet<UserBlock> UserBlocks { get; }

    DbSet<Report> Reports { get; }
    DbSet<ListingModerationLog> ListingModerationLogs { get; }
    DbSet<FraudCheck> FraudChecks { get; }
    DbSet<PriceEstimate> PriceEstimates { get; }
    DbSet<AuditLog> AuditLogs { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
