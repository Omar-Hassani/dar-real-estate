using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Geography;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using NetTopologySuite.Geometries;

namespace RealEstate.Domain.Entities.Identity;

/// <summary>Real-estate agency (مكتب عقاري). Owned by one user, may have several agents (users with AgencyId).</summary>
public class Agency : BaseEntity
{
    public string NameAr { get; set; } = default!;
    public string NameEn { get; set; } = default!;
    public string Slug { get; set; } = default!;
    public string? DescriptionAr { get; set; }
    public string? DescriptionEn { get; set; }
    public string? LogoUrl { get; set; }

    public string? LicenseNumber { get; set; }
    public VerificationStatus VerificationStatus { get; set; } = VerificationStatus.Pending;
    public DateTime? VerifiedAt { get; set; }

    public string PhoneNumber { get; set; } = default!;
    public string? WhatsAppNumber { get; set; }
    public string? Email { get; set; }

    public int GovernorateId { get; set; }
    public Governorate Governorate { get; set; } = default!;
    public int? CityId { get; set; }
    public City? City { get; set; }
    public string? AddressDetails { get; set; }
    public Point? Location { get; set; }

    public decimal RatingAverage { get; set; }
    public int RatingCount { get; set; }

    public Guid OwnerId { get; set; }
    public ApplicationUser Owner { get; set; } = default!;

    public ICollection<ApplicationUser> Agents { get; set; } = new List<ApplicationUser>();
    public ICollection<Listing> Listings { get; set; } = new List<Listing>();
    public ICollection<VerificationDocument> Documents { get; set; } = new List<VerificationDocument>();
}

/// <summary>Identity / license documents uploaded for verifying a user OR an agency (exactly one of UserId / AgencyId).</summary>
public class VerificationDocument : BaseEntity
{
    public Guid? UserId { get; set; }
    public ApplicationUser? User { get; set; }

    public Guid? AgencyId { get; set; }
    public Agency? Agency { get; set; }

    public VerificationDocumentType DocumentType { get; set; }
    /// <summary>Storage key in a PRIVATE bucket (never a public URL).</summary>
    public string FileKey { get; set; } = default!;

    public VerificationStatus Status { get; set; } = VerificationStatus.Pending;
    public Guid? ReviewedById { get; set; }
    public ApplicationUser? ReviewedBy { get; set; }
    public DateTime? ReviewedAt { get; set; }
    public string? ReviewNote { get; set; }
}
