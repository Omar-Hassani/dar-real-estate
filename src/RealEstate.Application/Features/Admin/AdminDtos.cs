using FluentValidation;
using Microsoft.Extensions.Localization;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Admin;

// ---------------- Moderation ----------------

public sealed class ModerationItemDto
{
    public Guid Id { get; init; }
    public long ReferenceNumber { get; init; }
    public string? Title { get; init; }
    public string? ThumbnailUrl { get; init; }
    public string PropertyType { get; init; } = default!;
    public OfferType OfferType { get; init; }
    public decimal Price { get; init; }
    public string Currency { get; init; } = default!;
    public string City { get; init; } = default!;
    public Guid OwnerId { get; init; }
    public string OwnerName { get; init; } = default!;
    public bool OwnerVerified { get; init; }
    public int OwnerRejectedCount { get; init; }
    public FraudRiskLevel? FraudRiskLevel { get; init; }
    public bool HasDuplicateImages { get; init; }
    public int PhotoCount { get; init; }
    public DateTime SubmittedAt { get; init; }
}

public sealed record ModerationLogDto(DateTime At, string? Reviewer, ListingStatus From, ListingStatus To, ModerationDecision Decision, string? Reason, string? InternalNote);

public sealed class AdminListingDto
{
    public ListingDetailsDto Listing { get; init; } = default!;
    public string? TitleAr { get; init; }
    public string? TitleEn { get; init; }
    public string? DescriptionAr { get; init; }
    public string? DescriptionEn { get; init; }
    public bool IsDeleted { get; init; }
    public string? OwnerPhone { get; init; }
    public IReadOnlyList<ModerationLogDto> History { get; init; } = [];
    public int OpenReports { get; init; }
}

public sealed record ApproveListingRequest(string? Note);
public sealed record RejectListingRequest(string Reason, string? InternalNote);
public sealed record UnpublishListingRequest(string Reason);

public sealed class PendingListingsQuery : PaginationParams
{
    /// <summary>Oldest first by default (FIFO queue).</summary>
    public bool NewestFirst { get; set; }
    public FraudRiskLevel? MinRisk { get; set; }
}

// ---------------- Reports ----------------

public sealed class AdminReportsQuery : PaginationParams
{
    public ReportStatus? Status { get; set; }
}

public sealed class AdminReportDto
{
    public Guid Id { get; init; }
    public string Reason { get; init; } = default!;
    public string? Details { get; init; }
    public ReportStatus Status { get; init; }
    public ReportAction ActionTaken { get; init; }
    public string? AdminNote { get; init; }
    public Guid ReporterId { get; init; }
    public string ReporterName { get; init; } = default!;
    public Guid? ListingId { get; init; }
    public long? ListingReference { get; init; }
    public string? ListingTitle { get; init; }
    public Guid? ReportedUserId { get; init; }
    public string? ReportedUserName { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? HandledAt { get; init; }
}

public sealed record HandleReportRequest(ReportStatus Status, ReportAction ActionTaken, string? AdminNote);

// ---------------- Users ----------------

public sealed class AdminUsersQuery : PaginationParams
{
    /// <summary>Name, phone or email.</summary>
    public string? Q { get; set; }
    public AccountType? AccountType { get; set; }
    public bool? IsBanned { get; set; }
}

public sealed class AdminUserDto
{
    public Guid Id { get; init; }
    public string FullName { get; init; } = default!;
    public string? PhoneNumber { get; init; }
    public string? Email { get; init; }
    public AccountType AccountType { get; init; }
    public VerificationStatus VerificationStatus { get; init; }
    public bool IsBanned { get; init; }
    public DateTimeOffset? BannedUntil { get; init; }
    public bool IsDeleted { get; init; }
    public int ListingsCount { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime? LastLoginAt { get; init; }
}

public sealed class AdminUserDetailsDto
{
    public AdminUserDto User { get; init; } = default!;
    public IReadOnlyList<string> Roles { get; init; } = [];
    public string? CountryOfResidence { get; init; }
    public Guid? AgencyId { get; init; }
    public string? AgencyName { get; init; }
    public int PublishedListings { get; init; }
    public int ReportsAgainst { get; init; }
}

public sealed record BanUserRequest(DateTime? Until, string Reason);
public sealed record SetRolesRequest(IReadOnlyList<string> Roles);

// ---------------- Agencies ----------------

public sealed class AdminAgenciesQuery : PaginationParams
{
    public VerificationStatus? VerificationStatus { get; set; }
    public string? Q { get; set; }
}

public sealed class AdminAgencyDto
{
    public Guid Id { get; init; }
    public string NameAr { get; init; } = default!;
    public string NameEn { get; init; } = default!;
    public string? LicenseNumber { get; init; }
    public VerificationStatus VerificationStatus { get; init; }
    public string OwnerName { get; init; } = default!;
    public string? OwnerPhone { get; init; }
    public string Governorate { get; init; } = default!;
    public int DocumentsCount { get; init; }
    public DateTime CreatedAt { get; init; }
}

public sealed record AdminDocumentDto(Guid Id, VerificationDocumentType Type, VerificationStatus Status, DateTime UploadedAt, string DownloadUrl);

public sealed class AdminAgencyDetailsDto
{
    public AdminAgencyDto Agency { get; init; } = default!;
    public string PhoneNumber { get; init; } = default!;
    public string? Email { get; init; }
    public string? AddressDetails { get; init; }
    public IReadOnlyList<AdminDocumentDto> Documents { get; init; } = [];
    public int AgentsCount { get; init; }
}

public sealed record VerifyAgencyRequest(string? Note);
public sealed record RejectAgencyRequest(string Reason);

public sealed record DocumentFile(Stream Content, string ContentType, string FileName);

// ---------------- Exchange rates ----------------

public sealed record AdminRateDto(int Id, ExchangeRateType Type, decimal Buy, decimal Sell, decimal Mid, DateTime EffectiveFrom,
    ExchangeRateSource Source, string? Provider, DateTime? LockedUntil, string? Note);

public sealed record SetManualRateRequest(decimal BuyRate, decimal SellRate, DateTime? LockedUntil, string? Note);

// ---------------- Stats ----------------

public sealed record CountByNameDto(string Name, int Count);

/// <summary>New listings / users created on one UTC day (chart series).</summary>
public sealed record DailyCountDto(DateOnly Date, int Listings, int Users);

public sealed record AdminStatsDto(
    IReadOnlyDictionary<ListingStatus, int> ListingsByStatus,
    int NewListings,
    int NewUsers,
    int TotalUsers,
    int PendingReviews,
    int OpenReports,
    int PendingAgencies,
    IReadOnlyList<CountByNameDto> TopGovernorates,
    IReadOnlyList<CountByNameDto> TopPropertyTypes,
    decimal? CurrentUsdToSyp,
    int PeriodDays,
    IReadOnlyList<DailyCountDto> Daily);

// ---------------- Validators ----------------

public sealed class RejectListingRequestValidator : AbstractValidator<RejectListingRequest>
{
    public RejectListingRequestValidator()
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.InternalNote).MaximumLength(2000);
    }
}

public sealed class UnpublishListingRequestValidator : AbstractValidator<UnpublishListingRequest>
{
    public UnpublishListingRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(1000);
}

public sealed class HandleReportRequestValidator : AbstractValidator<HandleReportRequest>
{
    public HandleReportRequestValidator()
    {
        RuleFor(x => x.Status).IsInEnum();
        RuleFor(x => x.ActionTaken).IsInEnum();
        RuleFor(x => x.AdminNote).MaximumLength(2000);
    }
}

public sealed class BanUserRequestValidator : AbstractValidator<BanUserRequest>
{
    public BanUserRequestValidator(IStringLocalizer<SharedResource> l, TimeProvider clock)
    {
        RuleFor(x => x.Reason).NotEmpty().MaximumLength(500);
        RuleFor(x => x.Until).Must(u => u > clock.GetUtcNow().UtcDateTime).When(x => x.Until.HasValue)
            .WithMessage(_ => l["Validation.FutureDate"]);
    }
}

public sealed class SetRolesRequestValidator : AbstractValidator<SetRolesRequest>
{
    public SetRolesRequestValidator() => RuleFor(x => x.Roles).NotNull();
}

public sealed class RejectAgencyRequestValidator : AbstractValidator<RejectAgencyRequest>
{
    public RejectAgencyRequestValidator() => RuleFor(x => x.Reason).NotEmpty().MaximumLength(1000);
}

public sealed class SetManualRateRequestValidator : AbstractValidator<SetManualRateRequest>
{
    public SetManualRateRequestValidator(IStringLocalizer<SharedResource> l, TimeProvider clock)
    {
        RuleFor(x => x.BuyRate).GreaterThan(0).LessThan(100_000);
        RuleFor(x => x.SellRate).GreaterThan(0).LessThan(100_000);
        RuleFor(x => x).Must(x => x.SellRate >= x.BuyRate).OverridePropertyName("sellRate").WithMessage(_ => l["Validation.SellAboveBuy"]);
        RuleFor(x => x.LockedUntil).Must(u => u > clock.GetUtcNow().UtcDateTime).When(x => x.LockedUntil.HasValue)
            .WithMessage(_ => l["Validation.FutureDate"]);
        RuleFor(x => x.Note).MaximumLength(500);
    }
}
