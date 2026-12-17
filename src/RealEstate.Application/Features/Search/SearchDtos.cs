using RealEstate.Application.Common.Pagination;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Search;

public enum ListingSort : byte
{
    Newest = 0,
    PriceAsc = 1,
    PriceDesc = 2,
    Nearest = 3,
    AreaDesc = 4
}

/// <summary>Advanced search filters (query string). All filters are optional and combined with AND.</summary>
public class SearchListingsQuery : PaginationParams
{
    // ---------- Offer ----------
    public OfferType? OfferType { get; set; }
    public RentPeriod? RentPeriod { get; set; }
    public int[]? PropertyTypeIds { get; set; }

    // ---------- Location ----------
    public int? GovernorateId { get; set; }
    public int? CityId { get; set; }
    public int[]? NeighborhoodIds { get; set; }

    // ---------- Price (in the selected currency; converted to USD with the current parallel-market rate) ----------
    public decimal? MinPrice { get; set; }
    public decimal? MaxPrice { get; set; }
    /// <summary>"USD" (default) or "SYP".</summary>
    public string Currency { get; set; } = "USD";

    // ---------- Size ----------
    public decimal? MinArea { get; set; }
    public decimal? MaxArea { get; set; }
    public byte? MinBedrooms { get; set; }
    public byte? MinBathrooms { get; set; }
    public short? MinFloor { get; set; }
    public short? MaxFloor { get; set; }

    // ---------- Specs / Syrian market ----------
    /// <summary>Minimum finishing level (Shell &lt; Regular &lt; Good &lt; Deluxe &lt; SuperDeluxe).</summary>
    public FinishingType? MinFinishing { get; set; }
    public FurnishingStatus? Furnishing { get; set; }
    public int[]? OwnershipTypeIds { get; set; }
    public byte? MinElectricityHours { get; set; }
    /// <summary>Listing must have ALL selected backup sources.</summary>
    public PowerBackup[]? PowerBackup { get; set; }
    /// <summary>Listing must have ALL selected water sources.</summary>
    public WaterSource[]? WaterSource { get; set; }
    /// <summary>Listing must have ALL selected amenities.</summary>
    public int[]? AmenityIds { get; set; }

    // ---------- Other ----------
    public bool? IsNegotiable { get; set; }
    public bool OnlyWithPhotos { get; set; }
    public int? PublishedWithinDays { get; set; }
    public Guid? AgencyId { get; set; }
    public bool OnlyVerifiedAdvertisers { get; set; }
    /// <summary>Only listings currently featured (home page carousel; served by IX_Listings_Featured).</summary>
    public bool OnlyFeatured { get; set; }

    /// <summary>Free text on title/description (SQL Server Full-Text).</summary>
    public string? Q { get; set; }

    // ---------- Geo ----------
    public double? Lat { get; set; }
    public double? Lng { get; set; }
    /// <summary>Radius around (Lat, Lng) in km.</summary>
    public double? RadiusKm { get; set; }
    public double? MinLat { get; set; }
    public double? MinLng { get; set; }
    public double? MaxLat { get; set; }
    public double? MaxLng { get; set; }

    public ListingSort Sort { get; set; } = ListingSort.Newest;

    public bool HasBoundingBox => MinLat.HasValue && MinLng.HasValue && MaxLat.HasValue && MaxLng.HasValue;
    public bool HasOrigin => Lat.HasValue && Lng.HasValue;
}

public sealed record SearchCountDto(int Total);

/// <summary>Minimal payload per marker (keeps the map endpoint fast).</summary>
public sealed record MapPointDto(Guid Id, double Lat, double Lng, decimal Price, string Currency, decimal PriceUsd, bool IsApproximate);

public sealed record MapPointsResult(IReadOnlyList<MapPointDto> Points, bool Truncated);
