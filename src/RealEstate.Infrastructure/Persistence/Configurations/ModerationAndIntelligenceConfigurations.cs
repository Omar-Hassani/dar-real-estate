using RealEstate.Domain.Entities.Auditing;
using RealEstate.Domain.Entities.Intelligence;
using RealEstate.Domain.Entities.Moderation;
using RealEstate.Domain.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static RealEstate.Infrastructure.Persistence.Extensions.ConfigurationExtensions;

namespace RealEstate.Infrastructure.Persistence.Configurations;

public class ReportConfiguration : IEntityTypeConfiguration<Report>
{
    public void Configure(EntityTypeBuilder<Report> b)
    {
        b.Property(x => x.Details).HasMaxLength(2000);
        b.Property(x => x.AdminNote).HasMaxLength(2000);
        b.ToTable(t => t.HasCheckConstraint("CK_Reports_Target",
            "[ListingId] IS NOT NULL OR [ReportedUserId] IS NOT NULL OR [ConversationId] IS NOT NULL"));

        b.HasIndex(x => new { x.Status, x.CreatedAt }).HasFilter(NotDeleted); // admin queue
        b.HasIndex(x => x.ListingId).HasFilter($"[ListingId] IS NOT NULL AND {NotDeleted}");
        b.HasIndex(x => x.ReportedUserId).HasFilter($"[ReportedUserId] IS NOT NULL AND {NotDeleted}");
        b.HasIndex(x => x.ConversationId).HasFilter($"[ConversationId] IS NOT NULL AND {NotDeleted}");
        // One open report per reporter per listing (anti-spam).
        b.HasIndex(x => new { x.ReporterId, x.ListingId }).IsUnique()
            .HasFilter($"[ListingId] IS NOT NULL AND [Status] IN ({(byte)ReportStatus.Open}, {(byte)ReportStatus.UnderReview}) AND {NotDeleted}");

        b.HasOne(x => x.Reporter).WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ReportedUser).WithMany().HasForeignKey(x => x.ReportedUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Conversation).WithMany().HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Reason).WithMany().HasForeignKey(x => x.ReasonId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.HandledBy).WithMany().HasForeignKey(x => x.HandledById).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ListingModerationLogConfiguration : IEntityTypeConfiguration<ListingModerationLog>
{
    public void Configure(EntityTypeBuilder<ListingModerationLog> b)
    {
        b.Property(x => x.Reason).HasMaxLength(1000);
        b.Property(x => x.InternalNote).HasMaxLength(2000);

        b.HasIndex(x => new { x.ListingId, x.CreatedAt });
        b.HasIndex(x => new { x.ReviewerId, x.CreatedAt }).HasFilter("[ReviewerId] IS NOT NULL"); // moderator KPIs

        b.HasOne(x => x.Listing).WithMany(l => l.ModerationLogs).HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Reviewer).WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PriceEstimateConfiguration : IEntityTypeConfiguration<PriceEstimate>
{
    public void Configure(EntityTypeBuilder<PriceEstimate> b)
    {
        b.Property(x => x.PricePerSqm).HasPrecision(18, 2);
        b.Property(x => x.DeviationPercent).HasPrecision(7, 2);
        b.Property(x => x.ConfidenceScore).HasPrecision(5, 4);
        b.Property(x => x.ModelVersion).HasMaxLength(50).IsUnicode(false).IsRequired();

        b.HasIndex(x => new { x.ListingId, x.CalculatedAt }).IsDescending(false, true);
        b.HasIndex(x => x.ListingId).IsUnique()
            .HasDatabaseName("UX_PriceEstimates_Latest")
            .HasFilter($"[IsLatest] = 1 AND {NotDeleted}");

        b.HasOne(x => x.Listing).WithMany(l => l.PriceEstimates).HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Currency).WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class FraudCheckConfiguration : IEntityTypeConfiguration<FraudCheck>
{
    public void Configure(EntityTypeBuilder<FraudCheck> b)
    {
        b.Property(x => x.RiskScore).HasPrecision(5, 4);
        b.Property(x => x.SignalsJson).IsRequired();
        b.Property(x => x.ModelVersion).HasMaxLength(50).IsUnicode(false).IsRequired();
        b.ToTable(t => t.HasCheckConstraint("CK_FraudChecks_SignalsJson", "ISJSON([SignalsJson]) = 1"));

        b.HasIndex(x => new { x.ListingId, x.CheckedAt }).IsDescending(false, true);
        b.HasIndex(x => x.UserId).HasFilter("[UserId] IS NOT NULL");
        b.HasIndex(x => x.DuplicateOfListingId).HasFilter("[DuplicateOfListingId] IS NOT NULL");
        // Review queue: flagged and not yet reviewed, riskiest first.
        b.HasIndex(x => x.RiskScore)
            .HasDatabaseName("IX_FraudChecks_ReviewQueue")
            .IsDescending()
            .HasFilter($"[Decision] = {(byte)FraudDecision.FlaggedForReview} AND [ReviewOutcome] IS NULL AND {NotDeleted}");

        b.HasOne(x => x.Listing).WithMany(l => l.FraudChecks).HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.DuplicateOfListing).WithMany().HasForeignKey(x => x.DuplicateOfListingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ReviewedBy).WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
    }
}

public class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).UseIdentityColumn();
        b.Property(x => x.EntityName).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.EntityId).HasMaxLength(128).IsUnicode(false).IsRequired();
        b.Property(x => x.ChangedColumns).HasMaxLength(2000).IsUnicode(false);
        b.Property(x => x.IpAddress).HasMaxLength(45).IsUnicode(false);
        b.Property(x => x.UserAgent).HasMaxLength(512);

        b.HasIndex(x => new { x.EntityName, x.EntityId, x.Timestamp });
        b.HasIndex(x => new { x.UserId, x.Timestamp }).HasFilter("[UserId] IS NOT NULL");
        b.HasIndex(x => x.Timestamp); // retention / archiving job
    }
}
