using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using static RealEstate.Infrastructure.Persistence.Extensions.ConfigurationExtensions;

namespace RealEstate.Infrastructure.Persistence.Configurations;

public class ListingConfiguration : IEntityTypeConfiguration<Listing>
{
    public const string ReferenceSequence = "ListingReferenceNumbers";

    /// <summary>Partial-index predicate: only live listings are searched by the public site (~a fraction of all rows).</summary>
    private static readonly string Published = $"[Status] = {(byte)ListingStatus.Published} AND [IsDeleted] = 0";

    public void Configure(EntityTypeBuilder<Listing> b)
    {
        // ---------- Columns ----------
        b.Property(x => x.ReferenceNumber)
            .HasDefaultValueSql($"NEXT VALUE FOR [{ReferenceSequence}]")
            .Metadata.SetAfterSaveBehavior(PropertySaveBehavior.Throw);
        b.Property(x => x.Slug).HasMaxLength(250).IsUnicode(false).IsRequired();

        b.Property(x => x.TitleAr).HasMaxLength(200);
        b.Property(x => x.TitleEn).HasMaxLength(200);
        b.Property(x => x.DescriptionAr).HasMaxLength(4000);
        b.Property(x => x.DescriptionEn).HasMaxLength(4000);

        // Price / PriceInUsd use the global decimal(18,2) convention.
        b.Property(x => x.Area).HasPrecision(10, 2);
        b.Property(x => x.PlotArea).HasPrecision(12, 2);
        b.Property(x => x.AddressDetails).HasMaxLength(500);
        b.Property(x => x.Location).AsGeography();
        b.Property(x => x.VirtualTourUrl).HasMaxLength(500);

        // ---------- Integrity rules ----------
        b.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Listings_Title", "[TitleAr] IS NOT NULL OR [TitleEn] IS NOT NULL");
            t.HasCheckConstraint("CK_Listings_RentPeriod",
                $"([OfferType] = {(byte)OfferType.Rent} AND [RentPeriod] IS NOT NULL) OR ([OfferType] = {(byte)OfferType.Sale} AND [RentPeriod] IS NULL)");
            t.HasCheckConstraint("CK_Listings_Price", "[Price] > 0 AND [PriceInUsd] >= 0");
            t.HasCheckConstraint("CK_Listings_Area", "[Area] > 0");
            t.HasCheckConstraint("CK_Listings_ElectricityHours", "[ElectricityHours] IS NULL OR [ElectricityHours] BETWEEN 0 AND 24");
            t.HasCheckConstraint("CK_Listings_Floor", "[Floor] IS NULL OR [Floor] BETWEEN -5 AND 200");
            t.HasCheckConstraint("CK_Listings_BuildYear", "[BuildYear] IS NULL OR [BuildYear] BETWEEN 1800 AND 2100");
        });

        // ---------- Indexes ----------
        // Unique, NOT filtered, bigint => also used as the KEY INDEX of the full-text index.
        b.HasIndex(x => x.ReferenceNumber).IsUnique().HasDatabaseName("UX_Listings_ReferenceNumber");

        // Main search paths (filtered to Published, covering the most common extra filters/sorts).
        b.HasIndex(x => new { x.CityId, x.OfferType, x.PropertyTypeId, x.PriceInUsd })
            .HasDatabaseName("IX_Listings_Search_City")
            .HasFilter(Published)
            .IncludeProperties(x => new { x.NeighborhoodId, x.Area, x.Bedrooms, x.PublishedAt, x.FeaturedUntil });

        b.HasIndex(x => new { x.GovernorateId, x.OfferType, x.PropertyTypeId, x.PriceInUsd })
            .HasDatabaseName("IX_Listings_Search_Governorate")
            .HasFilter(Published)
            .IncludeProperties(x => new { x.CityId, x.Area, x.Bedrooms, x.PublishedAt, x.FeaturedUntil });

        b.HasIndex(x => new { x.NeighborhoodId, x.OfferType, x.PriceInUsd })
            .HasDatabaseName("IX_Listings_Search_Neighborhood")
            .HasFilter($"{Published} AND [NeighborhoodId] IS NOT NULL")
            .IncludeProperties(x => new { x.PropertyTypeId, x.Area, x.Bedrooms, x.PublishedAt });

        // Country-wide browsing ("all apartments for rent") + newest-first sort.
        b.HasIndex(x => new { x.OfferType, x.PropertyTypeId, x.PublishedAt })
            .HasDatabaseName("IX_Listings_Search_Type_Newest")
            .IsDescending(false, false, true)
            .HasFilter(Published)
            .IncludeProperties(x => new { x.PriceInUsd, x.CityId });

        // Featured carousel.
        b.HasIndex(x => x.FeaturedUntil)
            .HasDatabaseName("IX_Listings_Featured")
            .HasFilter($"{Published} AND [FeaturedUntil] IS NOT NULL");

        // Back-office / jobs.
        b.HasIndex(x => new { x.OwnerId, x.Status }).HasFilter(NotDeleted);           // "My listings"
        b.HasIndex(x => new { x.AgencyId, x.Status }).HasFilter($"[AgencyId] IS NOT NULL AND {NotDeleted}");
        b.HasIndex(x => new { x.Status, x.CreatedAt }).HasFilter(NotDeleted);          // moderation queue
        b.HasIndex(x => x.ExpiresAt).HasDatabaseName("IX_Listings_Expiry").HasFilter(Published);

        // SPATIAL index on Location and FULL-TEXT index on titles/descriptions cannot be expressed
        // with Fluent API => created by raw SQL in migration "AddSpatialAndFullTextIndexes".

        // ---------- Relationships (Restrict everywhere: data is soft-deleted, never cascaded) ----------
        b.HasOne(x => x.Owner).WithMany(u => u.Listings).HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Agency).WithMany(a => a.Listings).HasForeignKey(x => x.AgencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.PropertyType).WithMany().HasForeignKey(x => x.PropertyTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Currency).WithMany().HasForeignKey(x => x.CurrencyId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.OwnershipType).WithMany().HasForeignKey(x => x.OwnershipTypeId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Governorate).WithMany().HasForeignKey(x => x.GovernorateId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.City).WithMany().HasForeignKey(x => x.CityId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne(x => x.Neighborhood).WithMany(n => n.Listings).HasForeignKey(x => x.NeighborhoodId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class ListingMediaConfiguration : IEntityTypeConfiguration<ListingMedia>
{
    public void Configure(EntityTypeBuilder<ListingMedia> b)
    {
        b.ToTable("ListingMedia");
        b.Property(x => x.StorageKey).HasMaxLength(500).IsRequired();
        b.Property(x => x.Url).HasMaxLength(1000).IsRequired();
        b.Property(x => x.ThumbnailUrl).HasMaxLength(1000);
        b.Property(x => x.MediumUrl).HasMaxLength(1000);

        b.HasIndex(x => new { x.ListingId, x.SortOrder }).HasFilter(NotDeleted);
        // Exactly one primary image per listing.
        b.HasIndex(x => x.ListingId).IsUnique()
            .HasDatabaseName("UX_ListingMedia_Primary")
            .HasFilter($"[IsPrimary] = 1 AND {NotDeleted}");
        // Exact duplicate-image lookup across all listings.
        b.HasIndex(x => x.PerceptualHash).HasFilter("[PerceptualHash] IS NOT NULL");

        // Media belongs to the listing => Cascade on physical delete (purge job).
        b.HasOne(x => x.Listing).WithMany(l => l.Media).HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class ListingAmenityConfiguration : IEntityTypeConfiguration<ListingAmenity>
{
    public void Configure(EntityTypeBuilder<ListingAmenity> b)
    {
        b.ToTable("ListingAmenities");
        b.HasKey(x => new { x.ListingId, x.AmenityId });
        // Reverse index: "listings having amenity X" (search filter).
        b.HasIndex(x => new { x.AmenityId, x.ListingId });

        // Join table has no IsDeleted: follow the parent's filter so EF doesn't return rows of deleted listings.
        b.HasQueryFilter(x => !x.Listing.IsDeleted);

        b.HasOne(x => x.Listing).WithMany(l => l.Amenities).HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Amenity).WithMany().HasForeignKey(x => x.AmenityId).OnDelete(DeleteBehavior.Restrict);
    }
}
