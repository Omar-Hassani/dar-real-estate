using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Listings;

public sealed record GeoPointDto(double Lat, double Lng);

public sealed record LookupItemDto(int Id, string Name, string? Icon = null);

/// <summary>Price in the original currency + USD (indexed, used for search) + new SYP equivalent.</summary>
public sealed class PriceDto
{
    public decimal Amount { get; init; }
    public string Currency { get; init; } = default!;
    public decimal AmountUsd { get; init; }
    /// <summary>Filled after the query from the current parallel-market rate.</summary>
    public decimal? AmountSyp { get; set; }
}

/// <summary>Create AND update payload (same shape). Bilingual fields: at least one title is required.</summary>
public sealed class ListingUpsertRequest
{
    public string? TitleAr { get; init; }
    public string? TitleEn { get; init; }
    public string? DescriptionAr { get; init; }
    public string? DescriptionEn { get; init; }

    public int PropertyTypeId { get; init; }
    public OfferType OfferType { get; init; }
    public RentPeriod? RentPeriod { get; init; }

    public decimal Price { get; init; }
    public int CurrencyId { get; init; }
    public bool IsNegotiable { get; init; }
    public byte? AdvancePaymentMonths { get; init; }

    public decimal Area { get; init; }
    public decimal? PlotArea { get; init; }
    public byte? Bedrooms { get; init; }
    public byte? Bathrooms { get; init; }
    public byte? LivingRooms { get; init; }
    public short? Floor { get; init; }
    public byte? TotalFloors { get; init; }
    public short? BuildYear { get; init; }
    /// <summary>JSON array, e.g. ["North","East"].</summary>
    public Direction Direction { get; init; }
    public FinishingType? Finishing { get; init; }
    public FurnishingStatus Furnishing { get; init; }

    public int? OwnershipTypeId { get; init; }
    public byte? ElectricityHours { get; init; }
    /// <summary>JSON array, e.g. ["Solar","Amperes"].</summary>
    public PowerBackup PowerBackup { get; init; }
    /// <summary>JSON array, e.g. ["Mains","Tank"].</summary>
    public WaterSource WaterSource { get; init; }

    public int GovernorateId { get; init; }
    public int CityId { get; init; }
    public int? NeighborhoodId { get; init; }
    public string? AddressDetails { get; init; }
    public GeoPointDto? Location { get; init; }
    public bool HideExactLocation { get; init; }
    public string? VirtualTourUrl { get; init; }

    public IReadOnlyList<int> AmenityIds { get; init; } = [];
}

/// <summary>Full listing for the owner's edit form (both languages, raw ids).</summary>
public sealed class ListingEditDto
{
    public Guid Id { get; init; }
    public long ReferenceNumber { get; init; }
    public string Slug { get; init; } = default!;
    public ListingStatus Status { get; init; }
    public string? RejectionReason { get; init; }
    public DateTime? PublishedAt { get; init; }
    public DateTime? ExpiresAt { get; init; }
    public ListingUpsertRequest Data { get; init; } = default!;
    public IReadOnlyList<Media.MediaDto> Media { get; init; } = [];
}

public sealed class OwnerSummaryDto
{
    public Guid Id { get; init; }
    public string FullName { get; init; } = default!;
    public string? AvatarUrl { get; init; }
    public AccountType AccountType { get; init; }
    public bool IsVerified { get; init; }
    public decimal RatingAverage { get; init; }
    public int RatingCount { get; init; }
    public DateTime MemberSince { get; init; }
}

public sealed record AgencySummaryDto(Guid Id, string Name, string Slug, string? LogoUrl, bool IsVerified);

public sealed record AmenityDto(int Id, string Name, string? Icon, AmenityCategory Category);

public sealed class ListingDetailsDto
{
    public Guid Id { get; init; }
    public long ReferenceNumber { get; init; }
    public string Slug { get; init; } = default!;
    public string? Title { get; init; }
    public string? Description { get; init; }
    public LookupItemDto PropertyType { get; init; } = default!;
    public OfferType OfferType { get; init; }
    public RentPeriod? RentPeriod { get; init; }
    public PriceDto Price { get; init; } = default!;
    public bool IsNegotiable { get; init; }
    public byte? AdvancePaymentMonths { get; init; }
    public ListingStatus Status { get; init; }
    public DateTime? PublishedAt { get; init; }
    public DateTime? ExpiresAt { get; init; }
    public bool IsFeatured { get; init; }
    public int ViewCount { get; init; }
    public int FavoriteCount { get; init; }

    public decimal Area { get; init; }
    public decimal? PlotArea { get; init; }
    public byte? Bedrooms { get; init; }
    public byte? Bathrooms { get; init; }
    public byte? LivingRooms { get; init; }
    public short? Floor { get; init; }
    public byte? TotalFloors { get; init; }
    public short? BuildYear { get; init; }
    public Direction Direction { get; init; }
    public FinishingType? Finishing { get; init; }
    public FurnishingStatus Furnishing { get; init; }

    public LookupItemDto? OwnershipType { get; init; }
    public byte? ElectricityHours { get; init; }
    public PowerBackup PowerBackup { get; init; }
    public WaterSource WaterSource { get; init; }

    public LookupItemDto Governorate { get; init; } = default!;
    public LookupItemDto City { get; init; } = default!;
    public LookupItemDto? Neighborhood { get; init; }
    public string? AddressDetails { get; init; }
    /// <summary>Approximate (fuzzed) when the owner hid the exact location.</summary>
    public GeoPointDto? Location { get; set; }
    public bool IsLocationApproximate { get; set; }

    public string? VirtualTourUrl { get; init; }
    public PriceIndicator? PriceIndicator { get; init; }
    public IReadOnlyList<AmenityDto> Amenities { get; init; } = [];
    public IReadOnlyList<Media.MediaDto> Media { get; init; } = [];

    public OwnerSummaryDto Owner { get; init; } = default!;
    public AgencySummaryDto? Agency { get; init; }

    public bool IsFavorite { get; set; }
    public bool IsOwner { get; set; }

    internal Guid OwnerId { get; init; }
    internal bool HideExactLocation { get; init; }
}

public sealed class ListingCardDto
{
    public Guid Id { get; init; }
    public long ReferenceNumber { get; init; }
    public string Slug { get; init; } = default!;
    public string? Title { get; init; }
    public string? ThumbnailUrl { get; init; }
    public int PhotoCount { get; init; }
    public PriceDto Price { get; init; } = default!;
    public OfferType OfferType { get; init; }
    public RentPeriod? RentPeriod { get; init; }
    public string PropertyType { get; init; } = default!;
    public decimal Area { get; init; }
    public byte? Bedrooms { get; init; }
    public byte? Bathrooms { get; init; }
    public string City { get; init; } = default!;
    public string? Neighborhood { get; init; }
    public bool IsFeatured { get; init; }
    public bool IsVerifiedAdvertiser { get; init; }
    public DateTime? PublishedAt { get; init; }
    public double? DistanceKm { get; init; }
    public bool IsFavorite { get; set; }
}

public sealed class MyListingDto
{
    public Guid Id { get; init; }
    public long ReferenceNumber { get; init; }
    public string Slug { get; init; } = default!;
    public string? Title { get; init; }
    public string? ThumbnailUrl { get; init; }
    public PriceDto Price { get; init; } = default!;
    /// <summary>Decides the closing action: Sold (sale) or Rented (rent).</summary>
    public OfferType OfferType { get; init; }
    public ListingStatus Status { get; init; }
    public string? RejectionReason { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? PublishedAt { get; init; }
    public DateTime? ExpiresAt { get; init; }
    public bool IsFeatured { get; init; }
    public int ViewCount { get; init; }
    public int FavoriteCount { get; init; }
    public int ContactCount { get; init; }
    public bool CanRenew { get; set; }
}

public sealed record MyListingsSummaryDto(int Draft, int PendingReview, int Published, int Rejected, int Sold, int Rented, int Expired, int ActiveLimit);

public sealed record ListingStatusDto(Guid Id, ListingStatus Status, DateTime? ExpiresAt, string? Message);

public sealed record ChangeListingStatusRequest(ListingStatus Status);

public enum ContactChannel : byte { Phone = 1, WhatsApp = 2 }

public sealed record RevealContactRequest(ContactChannel Channel);

public sealed record ContactInfoDto(string? PhoneNumber, string? WhatsAppNumber, string DisplayName);
