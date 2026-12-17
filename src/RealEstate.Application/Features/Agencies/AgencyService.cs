using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Common.Validation;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Features.Agencies;

public sealed record AgencyUpsertRequest(
    string NameAr,
    string NameEn,
    string? DescriptionAr,
    string? DescriptionEn,
    string? LicenseNumber,
    string PhoneNumber,
    string? WhatsAppNumber,
    string? Email,
    int GovernorateId,
    int? CityId,
    string? AddressDetails,
    GeoPointDto? Location);

public sealed class AgencyDto
{
    public Guid Id { get; init; }
    public string NameAr { get; init; } = default!;
    public string NameEn { get; init; } = default!;
    public string Slug { get; init; } = default!;
    public string? DescriptionAr { get; init; }
    public string? DescriptionEn { get; init; }
    public string? LogoUrl { get; init; }
    public string? LicenseNumber { get; init; }
    public VerificationStatus VerificationStatus { get; init; }
    public string PhoneNumber { get; init; } = default!;
    public string? WhatsAppNumber { get; init; }
    public string? Email { get; init; }
    public int GovernorateId { get; init; }
    public int? CityId { get; init; }
    public string? AddressDetails { get; init; }
    public GeoPointDto? Location { get; init; }
}

public sealed class AgencyPublicDto
{
    public Guid Id { get; init; }
    public string Name { get; init; } = default!;
    public string Slug { get; init; } = default!;
    public string? Description { get; init; }
    public string? LogoUrl { get; init; }
    public bool IsVerified { get; init; }
    public string Governorate { get; init; } = default!;
    public string? City { get; init; }
    public string? AddressDetails { get; init; }
    public GeoPointDto? Location { get; init; }
    public decimal RatingAverage { get; init; }
    public int RatingCount { get; init; }
    public int ActiveListingsCount { get; init; }
    public DateTime MemberSince { get; init; }
}

public sealed record VerificationDocumentDto(Guid Id, VerificationDocumentType DocumentType, VerificationStatus Status, DateTime CreatedAt);

/// <summary>Agency directory card.</summary>
public sealed record AgencyCardDto(Guid Id, string Name, string Slug, string? LogoUrl, string Governorate, string? City, int ActiveListingsCount, decimal RatingAverage, int RatingCount);

public sealed class AgenciesQuery : PaginationParams
{
    public int? GovernorateId { get; set; }
    public string? Q { get; set; }
}

public sealed class AgencyUpsertRequestValidator : AbstractValidator<AgencyUpsertRequest>
{
    public AgencyUpsertRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.NameAr).NotEmpty().MinimumLength(3).MaximumLength(200);
        RuleFor(x => x.NameEn).NotEmpty().MinimumLength(3).MaximumLength(200);
        RuleFor(x => x.DescriptionAr).MaximumLength(2000);
        RuleFor(x => x.DescriptionEn).MaximumLength(2000);
        RuleFor(x => x.LicenseNumber).MaximumLength(50);
        RuleFor(x => x.PhoneNumber).NotEmpty().ValidPhone(l);
        RuleFor(x => x.WhatsAppNumber).ValidPhone(l).When(x => !string.IsNullOrEmpty(x.WhatsAppNumber));
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrEmpty(x.Email));
        RuleFor(x => x.GovernorateId).GreaterThan(0);
        RuleFor(x => x.AddressDetails).MaximumLength(500);
        RuleFor(x => x.Location!).Must(p => p.Lat is >= -90 and <= 90 && p.Lng is >= -180 and <= 180 && new GeoCoordinate(p.Lat, p.Lng).IsInsideSyria)
            .When(x => x.Location is not null).WithMessage(_ => l["Validation.LocationOutsideSyria"]);
    }
}

public interface IAgencyService
{
    Task<AgencyDto> CreateAsync(AgencyUpsertRequest request, CancellationToken ct);
    Task<AgencyDto> GetMineAsync(CancellationToken ct);
    Task<AgencyDto> UpdateMineAsync(AgencyUpsertRequest request, CancellationToken ct);
    Task<string> UpdateLogoAsync(FileUpload file, CancellationToken ct);
    Task<VerificationDocumentDto> UploadDocumentAsync(VerificationDocumentType type, FileUpload file, CancellationToken ct);
    Task<AgencyPublicDto> GetBySlugAsync(string slug, CancellationToken ct);
    Task<PagedResult<ListingCardDto>> GetListingsAsync(string slug, PaginationParams paging, CancellationToken ct);
    Task<PagedResult<AgencyCardDto>> ListVerifiedAsync(AgenciesQuery query, CancellationToken ct);
}

public sealed class AgencyService(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IFileStorage storage,
    IImageProcessor images,
    IExchangeRateService rates,
    TimeProvider clock) : IAgencyService
{
    private static readonly string[] AllowedDocumentTypes = ["application/pdf", "image/jpeg", "image/png", "image/webp"];
    private const long MaxDocumentBytes = 10 * 1024 * 1024;

    public async Task<AgencyDto> CreateAsync(AgencyUpsertRequest request, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var user = await db.Users.FirstAsync(u => u.Id == userId, ct);
        if (user.AgencyId is not null || await db.Agencies.AnyAsync(a => a.OwnerId == userId, ct))
            throw new ConflictException("Agency.AlreadyExists");

        var agency = new Agency { OwnerId = userId, VerificationStatus = VerificationStatus.Pending };
        await ApplyAsync(agency, request, ct);
        db.Agencies.Add(agency);
        user.Agency = agency; // owner is also an agent of the agency (AgencyId fixed up by EF)

        await db.SaveChangesAsync(ct);
        return ToDto(agency);
    }

    public async Task<AgencyDto> GetMineAsync(CancellationToken ct) => ToDto(await GetOwnedAsync(ct));

    public async Task<AgencyDto> UpdateMineAsync(AgencyUpsertRequest request, CancellationToken ct)
    {
        var agency = await GetOwnedAsync(ct);
        var licenseChanged = !string.Equals(agency.LicenseNumber, request.LicenseNumber?.Trim(), StringComparison.Ordinal);
        await ApplyAsync(agency, request, ct);

        // A new license number must be verified again.
        if (licenseChanged && agency.VerificationStatus == VerificationStatus.Verified)
            agency.VerificationStatus = VerificationStatus.Pending;

        await db.SaveChangesAsync(ct);
        return ToDto(agency);
    }

    public async Task<string> UpdateLogoAsync(FileUpload file, CancellationToken ct)
    {
        var agency = await GetOwnedAsync(ct);
        byte[] bytes;
        try { bytes = await images.ProcessSquareImageAsync(file.Content, 400, ct); }
        catch (InvalidImageException) { throw new BusinessRuleException("Media.InvalidImage", file.FileName); }

        using var stream = new MemoryStream(bytes);
        agency.LogoUrl = await storage.SaveAsync($"agencies/{agency.Id:N}/logo-{clock.GetUtcNow().ToUnixTimeSeconds()}.webp",
            stream, "image/webp", StorageVisibility.Public, ct);
        await db.SaveChangesAsync(ct);
        return agency.LogoUrl;
    }

    public async Task<VerificationDocumentDto> UploadDocumentAsync(VerificationDocumentType type, FileUpload file, CancellationToken ct)
    {
        var agency = await GetOwnedAsync(ct);
        if (!AllowedDocumentTypes.Contains(file.ContentType) || file.Length > MaxDocumentBytes)
            throw new BusinessRuleException("Media.InvalidImage", file.FileName);

        var extension = file.ContentType switch { "application/pdf" => "pdf", "image/png" => "png", "image/webp" => "webp", _ => "jpg" };
        var key = $"verification/{agency.Id:N}/{Guid.NewGuid():N}.{extension}";
        await storage.SaveAsync(key, file.Content, file.ContentType, StorageVisibility.Private, ct);

        var doc = new VerificationDocument { AgencyId = agency.Id, DocumentType = type, FileKey = key, Status = VerificationStatus.Pending };
        db.VerificationDocuments.Add(doc);
        if (agency.VerificationStatus == VerificationStatus.Rejected) agency.VerificationStatus = VerificationStatus.Pending;
        await db.SaveChangesAsync(ct);

        return new VerificationDocumentDto(doc.Id, doc.DocumentType, doc.Status, doc.CreatedAt);
    }

    public async Task<AgencyPublicDto> GetBySlugAsync(string slug, CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        return await db.Agencies.AsNoTracking()
                   .Where(a => a.Slug == slug)
                   .Select(a => new AgencyPublicDto
                   {
                       Id = a.Id,
                       Name = ar ? a.NameAr : a.NameEn,
                       Slug = a.Slug,
                       Description = ar ? a.DescriptionAr ?? a.DescriptionEn : a.DescriptionEn ?? a.DescriptionAr,
                       LogoUrl = a.LogoUrl,
                       IsVerified = a.VerificationStatus == VerificationStatus.Verified,
                       Governorate = ar ? a.Governorate.NameAr : a.Governorate.NameEn,
                       City = a.City == null ? null : ar ? a.City.NameAr : a.City.NameEn,
                       AddressDetails = a.AddressDetails,
                       Location = a.Location == null ? null : new GeoPointDto(a.Location.Y, a.Location.X),
                       RatingAverage = a.RatingAverage,
                       RatingCount = a.RatingCount,
                       ActiveListingsCount = a.Listings.Count(l => l.Status == ListingStatus.Published),
                       MemberSince = a.CreatedAt
                   })
                   .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Entity.Agency", slug);
    }

    public async Task<PagedResult<ListingCardDto>> GetListingsAsync(string slug, PaginationParams paging, CancellationToken ct)
    {
        var agencyId = await db.Agencies.AsNoTracking().Where(a => a.Slug == slug).Select(a => (Guid?)a.Id).FirstOrDefaultAsync(ct)
                       ?? throw new NotFoundException("Entity.Agency", slug);
        var now = clock.GetUtcNow().UtcDateTime;

        var page = await db.Listings.AsNoTracking()
            .Where(x => x.AgencyId == agencyId && x.Status == ListingStatus.Published)
            .OrderByDescending(x => x.FeaturedUntil != null && x.FeaturedUntil > now).ThenByDescending(x => x.PublishedAt)
            .Select(ListingProjections.Card(Lang.IsArabic, now))
            .ToPagedResultAsync(paging, ct);

        await ListingProjections.FillSypAsync(page.Items.Select(i => i.Price), rates, ct);
        return page;
    }

    /// <summary>Public directory: verified agencies only, most active first.</summary>
    public async Task<PagedResult<AgencyCardDto>> ListVerifiedAsync(AgenciesQuery query, CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        var q = db.Agencies.AsNoTracking().Where(a => a.VerificationStatus == VerificationStatus.Verified);
        if (query.GovernorateId is { } gov) q = q.Where(a => a.GovernorateId == gov);
        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var term = query.Q.Trim();
            q = q.Where(a => a.NameAr.Contains(term) || a.NameEn.Contains(term));
        }

        return await q
            .Select(a => new
            {
                a.Id, NameAr = a.NameAr, NameEn = a.NameEn, a.Slug, a.LogoUrl,
                GovAr = a.Governorate.NameAr, GovEn = a.Governorate.NameEn,
                CityAr = a.City != null ? a.City.NameAr : null, CityEn = a.City != null ? a.City.NameEn : null,
                Active = a.Listings.Count(l => l.Status == ListingStatus.Published),
                a.RatingAverage, a.RatingCount
            })
            .OrderByDescending(a => a.Active).ThenBy(a => a.NameAr)
            .Select(a => new AgencyCardDto(a.Id, ar ? a.NameAr : a.NameEn, a.Slug, a.LogoUrl, ar ? a.GovAr : a.GovEn,
                ar ? a.CityAr : a.CityEn, a.Active, a.RatingAverage, a.RatingCount))
            .ToPagedResultAsync(query, ct);
    }

    private async Task<Agency> GetOwnedAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        return await db.Agencies.FirstOrDefaultAsync(a => a.OwnerId == userId, ct) ?? throw new NotFoundException("Entity.Agency");
    }

    private async Task ApplyAsync(Agency agency, AgencyUpsertRequest r, CancellationToken ct)
    {
        if (!await db.Governorates.AnyAsync(g => g.Id == r.GovernorateId, ct) ||
            (r.CityId is { } cityId && !await db.Cities.AnyAsync(c => c.Id == cityId && c.GovernorateId == r.GovernorateId, ct)))
            throw new BusinessRuleException("Listing.InvalidLocation");

        var slug = Slug.Generate(r.NameEn, "agency");
        if (await db.Agencies.AnyAsync(a => a.Slug == slug && a.Id != agency.Id, ct))
            throw new ConflictException("Agency.SlugTaken");

        agency.NameAr = r.NameAr.Trim();
        agency.NameEn = r.NameEn.Trim();
        agency.Slug = slug;
        agency.DescriptionAr = r.DescriptionAr?.Trim();
        agency.DescriptionEn = r.DescriptionEn?.Trim();
        agency.LicenseNumber = string.IsNullOrWhiteSpace(r.LicenseNumber) ? null : r.LicenseNumber.Trim();
        agency.PhoneNumber = PhoneNumber.Parse(r.PhoneNumber).Value;
        agency.WhatsAppNumber = PhoneNumber.Normalize(r.WhatsAppNumber);
        agency.Email = string.IsNullOrWhiteSpace(r.Email) ? null : r.Email.Trim();
        agency.GovernorateId = r.GovernorateId;
        agency.CityId = r.CityId;
        agency.AddressDetails = r.AddressDetails?.Trim();
        agency.Location = r.Location is null ? null : new GeoCoordinate(r.Location.Lat, r.Location.Lng).ToPoint();
    }

    private static AgencyDto ToDto(Agency a) => new()
    {
        Id = a.Id, NameAr = a.NameAr, NameEn = a.NameEn, Slug = a.Slug, DescriptionAr = a.DescriptionAr, DescriptionEn = a.DescriptionEn,
        LogoUrl = a.LogoUrl, LicenseNumber = a.LicenseNumber, VerificationStatus = a.VerificationStatus, PhoneNumber = a.PhoneNumber,
        WhatsAppNumber = a.WhatsAppNumber, Email = a.Email, GovernorateId = a.GovernorateId, CityId = a.CityId,
        AddressDetails = a.AddressDetails, Location = a.Location is null ? null : new GeoPointDto(a.Location.Y, a.Location.X)
    };
}
