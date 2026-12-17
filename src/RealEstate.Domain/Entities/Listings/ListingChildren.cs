using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Lookups;
using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Entities.Listings;

public class ListingMedia : BaseEntity
{
    public Guid ListingId { get; set; }
    public Listing Listing { get; set; } = default!;

    public MediaType MediaType { get; set; }
    /// <summary>Object-storage key; public URL is built from CDN base + key.</summary>
    public string StorageKey { get; set; } = default!;
    public string Url { get; set; } = default!;
    public string? ThumbnailUrl { get; set; }
    /// <summary>960px version for listing pages on slow connections (srcset).</summary>
    public string? MediumUrl { get; set; }

    public int SortOrder { get; set; }
    /// <summary>Exactly one primary image per listing (filtered unique index).</summary>
    public bool IsPrimary { get; set; }

    /// <summary>
    /// 64-bit perceptual hash (pHash/dHash) stored as bigint. Exact duplicates via index seek;
    /// near-duplicates via Hamming distance on the candidate set (see design doc).
    /// </summary>
    public long? PerceptualHash { get; set; }

    public int? Width { get; set; }
    public int? Height { get; set; }
    public long? FileSizeBytes { get; set; }
    public int? DurationSeconds { get; set; }
}

/// <summary>Pure M:N join table: composite PK, no surrogate key, no soft delete (rows are replaced on edit).</summary>
public class ListingAmenity
{
    public Guid ListingId { get; set; }
    public Listing Listing { get; set; } = default!;

    public int AmenityId { get; set; }
    public Amenity Amenity { get; set; } = default!;
}
