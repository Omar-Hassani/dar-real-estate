using RealEstate.Domain.Entities.Geography;
using RealEstate.Domain.Entities.Lookups;
using RealEstate.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RealEstate.Infrastructure.Persistence.Configurations;

public class GovernorateConfiguration : IEntityTypeConfiguration<Governorate>
{
    public void Configure(EntityTypeBuilder<Governorate> b)
    {
        b.ConfigureLookup();
        b.Property(x => x.Center).AsGeography();
    }
}

public class CityConfiguration : IEntityTypeConfiguration<City>
{
    public void Configure(EntityTypeBuilder<City> b)
    {
        b.ToTable("Cities");
        b.ConfigureLookup(uniqueSlug: false);
        b.Property(x => x.Center).AsGeography();
        b.HasIndex(x => new { x.GovernorateId, x.Slug }).IsUnique();

        b.HasOne(x => x.Governorate).WithMany(g => g.Cities)
            .HasForeignKey(x => x.GovernorateId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class NeighborhoodConfiguration : IEntityTypeConfiguration<Neighborhood>
{
    public void Configure(EntityTypeBuilder<Neighborhood> b)
    {
        b.ConfigureLookup(uniqueSlug: false);
        b.Property(x => x.Center).AsGeography();
        b.HasIndex(x => new { x.CityId, x.Slug }).IsUnique();

        b.HasOne(x => x.City).WithMany(c => c.Neighborhoods)
            .HasForeignKey(x => x.CityId).OnDelete(DeleteBehavior.Restrict);
    }
}

public class PropertyTypeConfiguration : IEntityTypeConfiguration<PropertyType>
{
    public void Configure(EntityTypeBuilder<PropertyType> b)
    {
        b.ConfigureLookup();
        b.Property(x => x.Icon).HasMaxLength(50).IsUnicode(false);
        b.Property(x => x.SupportsRooms).HasDefaultValue(true).HasSentinel(true);
    }
}

public class AmenityConfiguration : IEntityTypeConfiguration<Amenity>
{
    public void Configure(EntityTypeBuilder<Amenity> b)
    {
        b.ToTable("Amenities");
        b.ConfigureLookup();
        b.Property(x => x.Icon).HasMaxLength(50).IsUnicode(false);
    }
}

public class OwnershipTypeConfiguration : IEntityTypeConfiguration<OwnershipType>
{
    public void Configure(EntityTypeBuilder<OwnershipType> b)
    {
        b.ConfigureLookup();
        b.Property(x => x.DescriptionAr).HasMaxLength(1000);
        b.Property(x => x.DescriptionEn).HasMaxLength(1000);
    }
}

public class ReportReasonConfiguration : IEntityTypeConfiguration<ReportReason>
{
    public void Configure(EntityTypeBuilder<ReportReason> b)
    {
        b.ConfigureLookup();
        b.Property(x => x.AppliesToListing).HasDefaultValue(true).HasSentinel(true);
        b.Property(x => x.AppliesToUser).HasDefaultValue(true).HasSentinel(true);
    }
}

public class PaymentMethodConfiguration : IEntityTypeConfiguration<PaymentMethod>
{
    public void Configure(EntityTypeBuilder<PaymentMethod> b)
    {
        b.ConfigureLookup();
        b.Property(x => x.InstructionsAr).HasMaxLength(1000);
        b.Property(x => x.InstructionsEn).HasMaxLength(1000);
        b.Property(x => x.IsManual).HasDefaultValue(true).HasSentinel(true);
        b.Property(x => x.RequiresReceipt).HasDefaultValue(true).HasSentinel(true);
    }
}

public class CurrencyConfiguration : IEntityTypeConfiguration<Currency>
{
    public void Configure(EntityTypeBuilder<Currency> b)
    {
        b.ToTable("Currencies");
        b.ConfigureLookup();
        b.Property(x => x.Code).HasMaxLength(3).IsUnicode(false).IsFixedLength().IsRequired();
        b.Property(x => x.SymbolAr).HasMaxLength(10).IsRequired();
        b.Property(x => x.SymbolEn).HasMaxLength(10).IsRequired();
        b.HasIndex(x => x.Code).IsUnique();
        b.HasIndex(x => x.IsBase).IsUnique().HasFilter("[IsBase] = 1"); // only one base currency
    }
}
