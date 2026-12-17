using RealEstate.Domain.Entities.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static RealEstate.Infrastructure.Persistence.Extensions.ConfigurationExtensions;

namespace RealEstate.Infrastructure.Persistence.Configurations;

public class ApplicationUserConfiguration : IEntityTypeConfiguration<ApplicationUser>
{
    public void Configure(EntityTypeBuilder<ApplicationUser> b)
    {
        b.ToTable("Users");

        // NOTE: deliberately NO global soft-delete filter on users:
        //  - Listings/Messages keep a valid required navigation to their (deleted) author,
        //  - registration must still detect a soft-deleted account using the same phone.
        // Login/queries check IsDeleted explicitly.

        b.Property(x => x.FullName).HasMaxLength(150).IsRequired();
        b.Property(x => x.PhoneNumber).HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.WhatsAppNumber).HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.ProfileImageUrl).HasMaxLength(500);
        b.Property(x => x.CountryOfResidence).HasMaxLength(2).IsUnicode(false).IsFixedLength();
        b.Property(x => x.RatingAverage).HasPrecision(3, 2);
        // Existing accounts keep showing their online status (opt-out).
        b.Property(x => x.ShowOnlineStatus).HasDefaultValue(true);

        // Phone is the primary identifier => unique among non-deleted accounts.
        b.HasIndex(x => x.PhoneNumber)
            .IsUnique()
            .HasFilter("[PhoneNumber] IS NOT NULL AND [IsDeleted] = 0");
        b.HasIndex(x => x.AgencyId);
        b.HasIndex(x => new { x.AccountType, x.VerificationStatus });

        b.HasOne(x => x.Agency)
            .WithMany(a => a.Agents)
            .HasForeignKey(x => x.AgencyId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}

public class ApplicationRoleConfiguration : IEntityTypeConfiguration<ApplicationRole>
{
    public void Configure(EntityTypeBuilder<ApplicationRole> b) => b.ToTable("Roles");
}

public class AgencyConfiguration : IEntityTypeConfiguration<Agency>
{
    public void Configure(EntityTypeBuilder<Agency> b)
    {
        b.Property(x => x.NameAr).HasMaxLength(200).IsRequired();
        b.Property(x => x.NameEn).HasMaxLength(200).IsRequired();
        b.Property(x => x.Slug).HasMaxLength(200).IsUnicode(false).IsRequired();
        b.Property(x => x.DescriptionAr).HasMaxLength(2000);
        b.Property(x => x.DescriptionEn).HasMaxLength(2000);
        b.Property(x => x.LogoUrl).HasMaxLength(500);
        b.Property(x => x.LicenseNumber).HasMaxLength(50);
        b.Property(x => x.PhoneNumber).HasMaxLength(20).IsUnicode(false).IsRequired();
        b.Property(x => x.WhatsAppNumber).HasMaxLength(20).IsUnicode(false);
        b.Property(x => x.Email).HasMaxLength(256);
        b.Property(x => x.AddressDetails).HasMaxLength(500);
        b.Property(x => x.Location).AsGeography();
        b.Property(x => x.RatingAverage).HasPrecision(3, 2);

        b.HasIndex(x => x.Slug).IsUnique().HasFilter(NotDeleted);
        b.HasIndex(x => x.LicenseNumber).IsUnique().HasFilter("[LicenseNumber] IS NOT NULL AND [IsDeleted] = 0");
        b.HasIndex(x => x.OwnerId).IsUnique().HasFilter(NotDeleted); // one agency per owner account
        b.HasIndex(x => new { x.GovernorateId, x.CityId });

        b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Governorate).WithMany().HasForeignKey(x => x.GovernorateId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.City).WithMany().HasForeignKey(x => x.CityId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class VerificationDocumentConfiguration : IEntityTypeConfiguration<VerificationDocument>
{
    public void Configure(EntityTypeBuilder<VerificationDocument> b)
    {
        b.Property(x => x.FileKey).HasMaxLength(500).IsRequired();
        b.Property(x => x.ReviewNote).HasMaxLength(1000);

        b.ToTable(t => t.HasCheckConstraint("CK_VerificationDocuments_SingleOwner",
            "([UserId] IS NOT NULL AND [AgencyId] IS NULL) OR ([UserId] IS NULL AND [AgencyId] IS NOT NULL)"));

        b.HasIndex(x => x.UserId);
        b.HasIndex(x => x.AgencyId);
        b.HasIndex(x => new { x.Status, x.CreatedAt });

        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Agency).WithMany(a => a.Documents).HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.ReviewedBy).WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.Restrict);
    }
}

public class RefreshTokenConfiguration : IEntityTypeConfiguration<RefreshToken>
{
    public void Configure(EntityTypeBuilder<RefreshToken> b)
    {
        b.Ignore(x => x.IsActive);
        b.Property(x => x.TokenHash).HasMaxLength(128).IsUnicode(false).IsRequired();
        b.Property(x => x.ReplacedByTokenHash).HasMaxLength(128).IsUnicode(false);
        b.Property(x => x.CreatedByIp).HasMaxLength(45).IsUnicode(false);
        b.Property(x => x.RevokedByIp).HasMaxLength(45).IsUnicode(false);
        b.Property(x => x.DeviceInfo).HasMaxLength(256);

        b.HasIndex(x => x.TokenHash).IsUnique();
        b.HasIndex(x => new { x.UserId, x.ExpiresAt });

        // Tokens are meaningless without the user => cascade on (rare) physical delete.
        b.HasOne(x => x.User).WithMany(u => u.RefreshTokens).HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class OtpCodeConfiguration : IEntityTypeConfiguration<OtpCode>
{
    public void Configure(EntityTypeBuilder<OtpCode> b)
    {
        b.Property(x => x.PhoneNumber).HasMaxLength(20).IsUnicode(false).IsRequired();
        b.Property(x => x.CodeHash).HasMaxLength(128).IsUnicode(false).IsRequired();
        b.Property(x => x.IpAddress).HasMaxLength(45).IsUnicode(false);

        // Lookup of the latest code + rate limiting ("max 5 OTPs per phone per hour").
        b.HasIndex(x => new { x.PhoneNumber, x.Purpose, x.CreatedAt }).IsDescending(false, false, true);
        b.HasIndex(x => x.ExpiresAt); // purge job

        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}
