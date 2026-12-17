using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using RealEstate.Domain.Entities.Interaction;

namespace RealEstate.Infrastructure.Persistence.Configurations;

public class UserBlockConfiguration : IEntityTypeConfiguration<UserBlock>
{
    public void Configure(EntityTypeBuilder<UserBlock> b)
    {
        b.ToTable("UserBlocks", t => t.HasCheckConstraint("CK_UserBlocks_NotSelf", "[BlockerId] <> [BlockedId]"));
        b.HasKey(x => new { x.BlockerId, x.BlockedId });
        // "Is this pair blocked in either direction?" → both columns are looked up.
        b.HasIndex(x => x.BlockedId);

        b.HasOne(x => x.Blocker).WithMany().HasForeignKey(x => x.BlockerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Blocked).WithMany().HasForeignKey(x => x.BlockedId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class NotificationPreferenceConfiguration : IEntityTypeConfiguration<NotificationPreference>
{
    public void Configure(EntityTypeBuilder<NotificationPreference> b)
    {
        b.ToTable("NotificationPreferences");
        b.HasKey(x => new { x.UserId, x.Type, x.Channel });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class UserNotificationSettingsConfiguration : IEntityTypeConfiguration<UserNotificationSettings>
{
    public void Configure(EntityTypeBuilder<UserNotificationSettings> b)
    {
        b.ToTable("UserNotificationSettings", t => t.HasCheckConstraint("CK_UserNotificationSettings_QuietHours",
            "[QuietHoursEnabled] = 0 OR ([QuietHoursStart] IS NOT NULL AND [QuietHoursEnd] IS NOT NULL)"));
        b.HasKey(x => x.UserId);
        b.Property(x => x.TimeZone).HasMaxLength(64).IsUnicode(false).HasDefaultValue("Asia/Damascus");
        b.Property(x => x.SoundEnabled).HasDefaultValue(true);
        b.HasOne(x => x.User).WithOne().HasForeignKey<UserNotificationSettings>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class PushSubscriptionConfiguration : IEntityTypeConfiguration<PushSubscription>
{
    public void Configure(EntityTypeBuilder<PushSubscription> b)
    {
        b.ToTable("PushSubscriptions");
        // Push service URLs are long (FCM / Mozilla / Apple); 1000 chars keeps the unique index under the 1700-byte key limit.
        b.Property(x => x.Endpoint).HasMaxLength(1000).IsUnicode(false).IsRequired();
        b.Property(x => x.P256dh).HasMaxLength(200).IsUnicode(false).IsRequired();
        b.Property(x => x.Auth).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(x => x.UserAgent).HasMaxLength(300);

        b.HasIndex(x => x.Endpoint).IsUnique();
        b.HasIndex(x => x.UserId);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class NotificationDeliveryConfiguration : IEntityTypeConfiguration<NotificationDelivery>
{
    public void Configure(EntityTypeBuilder<NotificationDelivery> b)
    {
        b.ToTable("NotificationDeliveries");
        b.Property(x => x.LastError).HasMaxLength(1000);
        b.HasIndex(x => new { x.NotificationId, x.Channel }).IsUnique();
        b.HasOne(x => x.Notification).WithMany(n => n.Deliveries).HasForeignKey(x => x.NotificationId).OnDelete(DeleteBehavior.Cascade);
    }
}
