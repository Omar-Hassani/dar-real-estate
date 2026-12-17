using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Entities.Lookups;
using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Entities.Intelligence;

/// <summary>AI price estimate history. The latest indicator is denormalized to Listing.PriceIndicator.</summary>
public class PriceEstimate : BaseEntity, IAuditLogIgnored
{
    public Guid ListingId { get; set; }
    public Listing Listing { get; set; } = default!;

    public decimal EstimatedPrice { get; set; }
    public decimal? EstimatedPriceLow { get; set; }
    public decimal? EstimatedPriceHigh { get; set; }
    public int CurrencyId { get; set; }
    public Currency Currency { get; set; } = default!;
    public decimal? PricePerSqm { get; set; }

    public PriceIndicator Indicator { get; set; }
    /// <summary>(AskingPrice - Estimated) / Estimated * 100. decimal(7,2)</summary>
    public decimal DeviationPercent { get; set; }
    /// <summary>0..1, decimal(5,4)</summary>
    public decimal ConfidenceScore { get; set; }
    public int ComparablesCount { get; set; }

    public string ModelVersion { get; set; } = default!;
    public DateTime CalculatedAt { get; set; }
    public bool IsLatest { get; set; }
}

/// <summary>Output of the fraud-detection engine for a listing (and its owner).</summary>
public class FraudCheck : BaseEntity, IAuditLogIgnored
{
    public Guid ListingId { get; set; }
    public Listing Listing { get; set; } = default!;
    public Guid? UserId { get; set; }
    public ApplicationUser? User { get; set; }

    /// <summary>0..1, decimal(5,4)</summary>
    public decimal RiskScore { get; set; }
    public FraudRiskLevel RiskLevel { get; set; }
    public FraudDecision Decision { get; set; }

    /// <summary>JSON array of triggered signals: [{"code":"DUPLICATE_IMAGE","weight":0.4,"detail":"..."}].</summary>
    public string SignalsJson { get; set; } = default!;
    /// <summary>Set when an image/text duplicate of another listing was found.</summary>
    public Guid? DuplicateOfListingId { get; set; }
    public Listing? DuplicateOfListing { get; set; }

    public string ModelVersion { get; set; } = default!;
    public DateTime CheckedAt { get; set; }

    public FraudReviewOutcome? ReviewOutcome { get; set; }
    public Guid? ReviewedById { get; set; }
    public ApplicationUser? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
}
