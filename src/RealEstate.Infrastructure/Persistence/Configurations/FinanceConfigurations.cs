using RealEstate.Domain.Entities.Finance;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static RealEstate.Infrastructure.Persistence.Extensions.ConfigurationExtensions;

namespace RealEstate.Infrastructure.Persistence.Configurations;

public class ExchangeRateConfiguration : IEntityTypeConfiguration<ExchangeRate>
{
    public void Configure(EntityTypeBuilder<ExchangeRate> b)
    {
        b.Property(x => x.BuyRate).HasPrecision(18, 6);
        b.Property(x => x.SellRate).HasPrecision(18, 6);
        b.Property(x => x.MidRate).HasPrecision(18, 6);
        b.Property(x => x.ProviderName).HasMaxLength(50).IsUnicode(false);
        b.Property(x => x.Note).HasMaxLength(500);
        b.ToTable(t => t.HasCheckConstraint("CK_ExchangeRates_Rate",
            "[BuyRate] > 0 AND [SellRate] > 0 AND [MidRate] > 0 AND [SellRate] >= [BuyRate]"));

        // "Latest parallel-market rate for currency X" = TOP 1 ... ORDER BY EffectiveFrom DESC => index seek.
        b.HasIndex(x => new { x.CurrencyId, x.RateType, x.EffectiveFrom })
            .IsUnique().IsDescending(false, false, true).HasFilter(NotDeleted)
            .IncludeProperties(x => new { x.MidRate, x.LockedUntil });

        b.HasOne(x => x.Currency).WithMany(c => c.ExchangeRates).HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class SubscriptionPlanConfiguration : IEntityTypeConfiguration<SubscriptionPlan>
{
    public void Configure(EntityTypeBuilder<SubscriptionPlan> b)
    {
        b.ConfigureLookup();
        b.Property(x => x.DescriptionAr).HasMaxLength(1000);
        b.Property(x => x.DescriptionEn).HasMaxLength(1000);
        b.ToTable(t => t.HasCheckConstraint("CK_SubscriptionPlans_Values", "[Price] >= 0 AND [DurationDays] > 0"));
        b.HasOne(x => x.Currency).WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class UserSubscriptionConfiguration : IEntityTypeConfiguration<UserSubscription>
{
    public void Configure(EntityTypeBuilder<UserSubscription> b)
    {
        b.HasIndex(x => new { x.UserId, x.Status, x.EndsAt }).HasFilter(NotDeleted);
        b.HasIndex(x => x.AgencyId).HasFilter($"[AgencyId] IS NOT NULL AND {NotDeleted}");
        b.HasIndex(x => x.EndsAt).HasFilter($"[Status] = {(byte)SubscriptionStatus.Active} AND {NotDeleted}"); // expiry job

        b.HasOne(x => x.User).WithMany(u => u.Subscriptions).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Agency).WithMany().HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ListingPromotionConfiguration : IEntityTypeConfiguration<ListingPromotion>
{
    public void Configure(EntityTypeBuilder<ListingPromotion> b)
    {
        b.ToTable(t => t.HasCheckConstraint("CK_ListingPromotions_Dates", "[EndsAt] > [StartsAt]"));
        b.HasIndex(x => new { x.ListingId, x.EndsAt }).HasFilter(NotDeleted);

        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.UserSubscription).WithMany().HasForeignKey(x => x.UserSubscriptionId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PaymentConfiguration : IEntityTypeConfiguration<Payment>
{
    public const string ReferenceSequence = "PaymentReferenceNumbers";

    public void Configure(EntityTypeBuilder<Payment> b)
    {
        b.Property(x => x.ReferenceNumber)
            .HasDefaultValueSql($"NEXT VALUE FOR [{ReferenceSequence}]")
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        b.Property(x => x.TransactionReference).HasMaxLength(100);
        b.Property(x => x.ReceiptImageUrl).HasMaxLength(1000);
        b.Property(x => x.PayerNote).HasMaxLength(1000);
        b.Property(x => x.AdminNote).HasMaxLength(1000);
        b.ToTable(t => t.HasCheckConstraint("CK_Payments_Amount", "[Amount] > 0"));

        b.HasIndex(x => x.ReferenceNumber).IsUnique();
        b.HasIndex(x => new { x.UserId, x.CreatedAt }).IsDescending(false, true);
        // Admin queue of manual payments waiting for receipt verification.
        b.HasIndex(x => x.CreatedAt)
            .HasDatabaseName("IX_Payments_AwaitingVerification")
            .HasFilter($"[Status] = {(byte)PaymentStatus.AwaitingVerification} AND {NotDeleted}");
        // Detect a transfer receipt number reused for two payments.
        b.HasIndex(x => new { x.PaymentMethodId, x.TransactionReference })
            .HasFilter("[TransactionReference] IS NOT NULL");

        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Plan).WithMany().HasForeignKey(x => x.PlanId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Currency).WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.PaymentMethod).WithMany().HasForeignKey(x => x.PaymentMethodId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.VerifiedBy).WithMany().HasForeignKey(x => x.VerifiedById).OnDelete(DeleteBehavior.Restrict);
    }
}
