using RealEstate.Domain.Entities.Interaction;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static RealEstate.Infrastructure.Persistence.Extensions.ConfigurationExtensions;

namespace RealEstate.Infrastructure.Persistence.Configurations;

public class FavoriteConfiguration : IEntityTypeConfiguration<Favorite>
{
    public void Configure(EntityTypeBuilder<Favorite> b)
    {
        b.HasIndex(x => new { x.UserId, x.ListingId }).IsUnique().HasFilter(NotDeleted);
        b.HasIndex(x => x.ListingId).HasFilter(NotDeleted); // price-drop notifications / counters

        b.HasOne(x => x.User).WithMany(u => u.Favorites).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class SavedSearchConfiguration : IEntityTypeConfiguration<SavedSearch>
{
    public void Configure(EntityTypeBuilder<SavedSearch> b)
    {
        b.Property(x => x.Name).HasMaxLength(150).IsRequired();
        b.Property(x => x.FiltersJson).IsRequired(); // nvarchar(max)
        b.ToTable(t => t.HasCheckConstraint("CK_SavedSearches_FiltersJson", "ISJSON([FiltersJson]) = 1"));

        b.HasIndex(x => x.UserId).HasFilter(NotDeleted);
        // Matcher job: "which active saved searches could match this new listing?"
        b.HasIndex(x => new { x.CityId, x.OfferType, x.PropertyTypeId })
            .HasDatabaseName("IX_SavedSearches_Matcher")
            .HasFilter($"[NotificationsEnabled] = 1 AND {NotDeleted}")
            .IncludeProperties(x => new { x.GovernorateId, x.Frequency, x.LastNotifiedAt });

        b.HasOne(x => x.User).WithMany(u => u.SavedSearches).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.PropertyType).WithMany().HasForeignKey(x => x.PropertyTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Governorate).WithMany().HasForeignKey(x => x.GovernorateId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.City).WithMany().HasForeignKey(x => x.CityId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ConversationConfiguration : IEntityTypeConfiguration<Conversation>
{
    public void Configure(EntityTypeBuilder<Conversation> b)
    {
        b.Property(x => x.LastMessagePreview).HasMaxLength(200);
        // LastMessageId / LastMessageSenderId are denormalized pointers (no FK: avoids a cycle with Messages).
        b.ToTable(t => t.HasCheckConstraint("CK_Conversations_DifferentUsers", "[InitiatorId] <> [RecipientId]"));

        b.HasIndex(x => new { x.ListingId, x.InitiatorId }).IsUnique().HasFilter(NotDeleted);
        // Inbox of each side, newest first.
        b.HasIndex(x => new { x.InitiatorId, x.LastMessageAt }).IsDescending(false, true).HasFilter(NotDeleted);
        b.HasIndex(x => new { x.RecipientId, x.LastMessageAt }).IsDescending(false, true).HasFilter(NotDeleted);

        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Initiator).WithMany().HasForeignKey(x => x.InitiatorId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Recipient).WithMany().HasForeignKey(x => x.RecipientId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class MessageConfiguration : IEntityTypeConfiguration<Message>
{
    public void Configure(EntityTypeBuilder<Message> b)
    {
        b.Property(x => x.Body).HasMaxLength(4000);
        b.Property(x => x.AttachmentUrl).HasMaxLength(1000);
        b.Property(x => x.AttachmentThumbnailUrl).HasMaxLength(1000);
        // Existing rows get their own random id so the unique index below can be created.
        b.Property(x => x.ClientMessageId).HasDefaultValueSql("NEWID()");
        b.ToTable(t => t.HasCheckConstraint("CK_Messages_Content",
            "[Body] IS NOT NULL OR [AttachmentUrl] IS NOT NULL OR [SharedListingId] IS NOT NULL"));

        // Cursor pagination: (CreatedAt, Id) is a total order inside a conversation.
        b.HasIndex(x => new { x.ConversationId, x.CreatedAt, x.Id });
        b.HasIndex(x => x.SenderId);
        // Idempotent send: a retried message (same client id) is detected instead of duplicated.
        b.HasIndex(x => new { x.SenderId, x.ClientMessageId }).IsUnique();

        // Messages are part of the conversation aggregate => Cascade.
        b.HasOne(x => x.Conversation).WithMany(c => c.Messages).HasForeignKey(x => x.ConversationId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Sender).WithMany().HasForeignKey(x => x.SenderId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.SharedListing).WithMany().HasForeignKey(x => x.SharedListingId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.Property(x => x.TitleAr).HasMaxLength(200).IsRequired();
        b.Property(x => x.TitleEn).HasMaxLength(200).IsRequired();
        b.Property(x => x.BodyAr).HasMaxLength(1000);
        b.Property(x => x.BodyEn).HasMaxLength(1000);
        b.Property(x => x.DataJson).HasMaxLength(2000);
        b.Property(x => x.LinkPath).HasMaxLength(500).IsUnicode(false);
        b.Property(x => x.GroupKey).HasMaxLength(100).IsUnicode(false);
        b.Property(x => x.Count).HasDefaultValue(1);

        // Bell icon: unread count + latest list.
        b.HasIndex(x => new { x.UserId, x.IsRead, x.CreatedAt }).IsDescending(false, false, true).HasFilter(NotDeleted);
        // At most one UNREAD notification per group (e.g. per conversation): new events update it.
        b.HasIndex(x => new { x.UserId, x.GroupKey }).IsUnique()
            .HasFilter($"[GroupKey] IS NOT NULL AND [IsRead] = 0 AND {NotDeleted}");

        b.HasOne(x => x.User).WithMany(u => u.Notifications).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ReviewConfiguration : IEntityTypeConfiguration<Review>
{
    public void Configure(EntityTypeBuilder<Review> b)
    {
        b.Property(x => x.Comment).HasMaxLength(2000);
        b.Property(x => x.OwnerReply).HasMaxLength(2000);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Reviews_Rating", "[Rating] BETWEEN 1 AND 5");
            t.HasCheckConstraint("CK_Reviews_SingleTarget",
                "([TargetUserId] IS NOT NULL AND [TargetAgencyId] IS NULL) OR ([TargetUserId] IS NULL AND [TargetAgencyId] IS NOT NULL)");
            t.HasCheckConstraint("CK_Reviews_NotSelf", "[TargetUserId] IS NULL OR [TargetUserId] <> [ReviewerId]");
        });

        // One review per reviewer per target.
        b.HasIndex(x => new { x.ReviewerId, x.TargetUserId }).IsUnique()
            .HasFilter($"[TargetUserId] IS NOT NULL AND {NotDeleted}");
        b.HasIndex(x => new { x.ReviewerId, x.TargetAgencyId }).IsUnique()
            .HasFilter($"[TargetAgencyId] IS NOT NULL AND {NotDeleted}");
        b.HasIndex(x => new { x.TargetUserId, x.Status }).HasFilter($"[TargetUserId] IS NOT NULL AND {NotDeleted}");
        b.HasIndex(x => new { x.TargetAgencyId, x.Status }).HasFilter($"[TargetAgencyId] IS NOT NULL AND {NotDeleted}");

        b.HasOne(x => x.Reviewer).WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TargetUser).WithMany().HasForeignKey(x => x.TargetUserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.TargetAgency).WithMany().HasForeignKey(x => x.TargetAgencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ViewingRequestConfiguration : IEntityTypeConfiguration<ViewingRequest>
{
    public void Configure(EntityTypeBuilder<ViewingRequest> b)
    {
        b.Property(x => x.RequesterTimeZone).HasMaxLength(64).IsUnicode(false);
        b.Property(x => x.ProxyName).HasMaxLength(150);
        b.Property(x => x.ProxyPhone).HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.Notes).HasMaxLength(2000);
        b.Property(x => x.InspectionReport).HasMaxLength(4000);
        b.Property(x => x.Fee).HasPrecision(18, 2);

        b.HasIndex(x => new { x.ListingId, x.Status }).HasFilter(NotDeleted);
        b.HasIndex(x => new { x.RequesterId, x.CreatedAt }).HasFilter(NotDeleted);
        b.HasIndex(x => new { x.AssignedToId, x.Status }).HasFilter($"[AssignedToId] IS NOT NULL AND {NotDeleted}");

        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Requester).WithMany().HasForeignKey(x => x.RequesterId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.AssignedTo).WithMany().HasForeignKey(x => x.AssignedToId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.FeeCurrency).WithMany().HasForeignKey(x => x.FeeCurrencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Payment).WithMany().HasForeignKey(x => x.PaymentId).OnDelete(DeleteBehavior.Restrict);
    }
}
