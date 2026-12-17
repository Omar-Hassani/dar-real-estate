using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Auditing;
using RealEstate.Domain.Entities.Finance;
using RealEstate.Domain.Entities.Geography;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Entities.Intelligence;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Entities.Lookups;
using RealEstate.Domain.Entities.Moderation;
using RealEstate.Infrastructure.Persistence.Configurations;
using RealEstate.Infrastructure.Persistence.Extensions;
using RealEstate.Infrastructure.Persistence.Seed;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace RealEstate.Infrastructure.Persistence;

public class ApplicationDbContext(DbContextOptions<ApplicationDbContext> options)
    : IdentityDbContext<ApplicationUser, ApplicationRole, Guid>(options), IApplicationDbContext
{
    // ---------- Accounts ----------
    public DbSet<Agency> Agencies => Set<Agency>();
    public DbSet<VerificationDocument> VerificationDocuments => Set<VerificationDocument>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<OtpCode> OtpCodes => Set<OtpCode>();

    // ---------- Geography ----------
    public DbSet<Governorate> Governorates => Set<Governorate>();
    public DbSet<City> Cities => Set<City>();
    public DbSet<Neighborhood> Neighborhoods => Set<Neighborhood>();

    // ---------- Lookups ----------
    public DbSet<PropertyType> PropertyTypes => Set<PropertyType>();
    public DbSet<Amenity> Amenities => Set<Amenity>();
    public DbSet<OwnershipType> OwnershipTypes => Set<OwnershipType>();
    public DbSet<ReportReason> ReportReasons => Set<ReportReason>();
    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();
    public DbSet<Currency> Currencies => Set<Currency>();

    // ---------- Listings ----------
    public DbSet<Listing> Listings => Set<Listing>();
    public DbSet<ListingMedia> ListingMedia => Set<ListingMedia>();
    public DbSet<ListingAmenity> ListingAmenities => Set<ListingAmenity>();

    // ---------- Finance ----------
    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();
    public DbSet<SubscriptionPlan> SubscriptionPlans => Set<SubscriptionPlan>();
    public DbSet<UserSubscription> UserSubscriptions => Set<UserSubscription>();
    public DbSet<ListingPromotion> ListingPromotions => Set<ListingPromotion>();
    public DbSet<Payment> Payments => Set<Payment>();

    // ---------- Interaction ----------
    public DbSet<Favorite> Favorites => Set<Favorite>();
    public DbSet<SavedSearch> SavedSearches => Set<SavedSearch>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<Message> Messages => Set<Message>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<NotificationDelivery> NotificationDeliveries => Set<NotificationDelivery>();
    public DbSet<NotificationPreference> NotificationPreferences => Set<NotificationPreference>();
    public DbSet<UserNotificationSettings> UserNotificationSettings => Set<UserNotificationSettings>();
    public DbSet<PushSubscription> PushSubscriptions => Set<PushSubscription>();
    public DbSet<UserBlock> UserBlocks => Set<UserBlock>();
    public DbSet<Review> Reviews => Set<Review>();
    public DbSet<ViewingRequest> ViewingRequests => Set<ViewingRequest>();

    // ---------- Moderation / AI / Audit ----------
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<ListingModerationLog> ListingModerationLogs => Set<ListingModerationLog>();
    public DbSet<PriceEstimate> PriceEstimates => Set<PriceEstimate>();
    public DbSet<FraudCheck> FraudChecks => Set<FraudCheck>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        // Money everywhere: decimal(18,2). Exceptions (rates, scores, areas) are set explicitly per property.
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
        configurationBuilder.Properties<decimal?>().HavePrecision(18, 2);

        // All timestamps are UTC: stored as datetime2, read back with Kind = Utc.
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<NullableUtcDateTimeConverter>();
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder); // Identity tables first

        // Shorter Identity table names.
        builder.Entity<IdentityUserRole<Guid>>().ToTable("UserRoles");
        builder.Entity<IdentityUserClaim<Guid>>().ToTable("UserClaims");
        builder.Entity<IdentityUserLogin<Guid>>().ToTable("UserLogins");
        builder.Entity<IdentityUserToken<Guid>>().ToTable("UserTokens");
        builder.Entity<IdentityRoleClaim<Guid>>().ToTable("RoleClaims");

        // Human-readable numbers (listing #100245, invoice #500012).
        builder.HasSequence<long>(ListingConfiguration.ReferenceSequence).StartsAt(100_000).IncrementsBy(1);
        builder.HasSequence<long>(PaymentConfiguration.ReferenceSequence).StartsAt(500_000).IncrementsBy(1);

        builder.ApplyConfigurationsFromAssembly(typeof(ApplicationDbContext).Assembly);

        ApplySoftDeleteQueryFilters(builder);

        SeedData.Apply(builder);
    }

    /// <summary>
    /// Global query filter "IsDeleted = 0" on every ISoftDeletable entity, except ApplicationUser (see its configuration).
    /// Bypass with .IgnoreQueryFilters() in admin screens.
    /// </summary>
    private static void ApplySoftDeleteQueryFilters(ModelBuilder builder)
    {
        foreach (var entityType in builder.Model.GetEntityTypes())
        {
            var clrType = entityType.ClrType;
            if (!typeof(ISoftDeletable).IsAssignableFrom(clrType) || clrType == typeof(ApplicationUser))
                continue;
            if (entityType.BaseType is not null) // filters go on the root of a hierarchy only
                continue;

            builder.Entity(clrType).HasQueryFilter(ConfigurationExtensions.BuildSoftDeleteFilter(clrType));
        }
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        v => v.Kind == DateTimeKind.Utc ? v : v.ToUniversalTime(),
        v => DateTime.SpecifyKind(v, DateTimeKind.Utc));

    private sealed class NullableUtcDateTimeConverter() : ValueConverter<DateTime?, DateTime?>(
        v => v.HasValue ? (v.Value.Kind == DateTimeKind.Utc ? v : v.Value.ToUniversalTime()) : v,
        v => v.HasValue ? DateTime.SpecifyKind(v.Value, DateTimeKind.Utc) : v);
}
