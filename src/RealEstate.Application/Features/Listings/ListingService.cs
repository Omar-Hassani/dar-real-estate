using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Jobs;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Media;
using RealEstate.Domain.Entities.Intelligence;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Entities.Moderation;
using RealEstate.Domain.Enums;
using RealEstate.Domain.Rules;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Features.Listings;

public interface IListingService
{
    Task<ListingEditDto> CreateAsync(ListingUpsertRequest request, CancellationToken ct);
    Task<(ListingEditDto Listing, bool SentToReview)> UpdateAsync(Guid id, ListingUpsertRequest request, CancellationToken ct);
    Task<ListingEditDto> GetForEditAsync(Guid id, CancellationToken ct);
    Task DeleteAsync(Guid id, CancellationToken ct);
    Task<ListingStatusDto> SubmitAsync(Guid id, CancellationToken ct);
    Task<ListingStatusDto> ChangeStatusAsync(Guid id, ListingStatus status, CancellationToken ct);
    Task<ListingStatusDto> RenewAsync(Guid id, CancellationToken ct);
    Task<ListingDetailsDto> GetByIdAsync(Guid id, CancellationToken ct);
    Task<ListingDetailsDto> GetBySlugAsync(string slug, CancellationToken ct);
    Task<PagedResult<MyListingDto>> GetMineAsync(ListingStatus? status, PaginationParams paging, CancellationToken ct);
    Task<MyListingsSummaryDto> GetMySummaryAsync(CancellationToken ct);
    Task<IReadOnlyList<ListingCardDto>> GetSimilarAsync(Guid id, int take, CancellationToken ct);
    Task<ContactInfoDto> RevealContactAsync(Guid id, ContactChannel channel, CancellationToken ct);
}

public sealed class ListingService(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IExchangeRateService rates,
    IViewCounter viewCounter,
    IFraudDetector fraudDetector,
    IBackgroundJobQueue jobs,
    IOptions<AlertOptions> alertOptions,
    IOptions<ListingOptions> options,
    TimeProvider clock) : IListingService
{
    private readonly ListingOptions _o = options.Value;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    // ---------------- Commands ----------------

    public async Task<ListingEditDto> CreateAsync(ListingUpsertRequest request, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var owner = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.AgencyId, AgencyVerified = u.Agency != null && u.Agency.VerificationStatus == VerificationStatus.Verified })
            .FirstAsync(ct);

        // Id is left empty: EF Core assigns a SQL-Server-friendly sequential Guid on Add (Guid v7 is NOT sequential for SQL Server).
        var listing = new Listing
        {
            OwnerId = userId,
            AgencyId = owner.AgencyVerified ? owner.AgencyId : null,
            Status = ListingStatus.Draft
        };

        await ApplyAsync(listing, request, ct);
        db.Listings.Add(listing);
        await db.SaveChangesAsync(ct);

        return await GetForEditAsync(listing.Id, ct);
    }

    public async Task<(ListingEditDto Listing, bool SentToReview)> UpdateAsync(Guid id, ListingUpsertRequest request, CancellationToken ct)
    {
        var listing = await db.Listings.Include(x => x.Amenities).FirstOrDefaultAsync(x => x.Id == id, ct)
                      ?? throw new NotFoundException("Entity.Listing", id);
        currentUser.EnsureCanManage(listing);
        if (!ListingStateMachine.IsEditable(listing.Status)) throw new BusinessRuleException("Listing.NotEditable");

        var before = ContentSignature(listing);
        var previousPriceUsd = listing.PriceInUsd;
        await ApplyAsync(listing, request, ct);

        // Price / negotiable / amenities changes stay live; text, type, size or location changes need a new review.
        var sentToReview = listing.Status == ListingStatus.Published && ContentSignature(listing) != before;
        if (sentToReview) listing.SendBackToReview();

        await db.SaveChangesAsync(ct);

        // A real price cut on a live listing → users who favorited it are told (after the commit).
        var minRatio = alertOptions.Value.PriceDropMinPercent / 100m;
        if (listing.Status == ListingStatus.Published && previousPriceUsd > 0 &&
            (previousPriceUsd - listing.PriceInUsd) / previousPriceUsd >= minRatio)
            jobs.ListingPriceDropped(listing.Id, previousPriceUsd);
        return (await GetForEditAsync(id, ct), sentToReview);
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct)
    {
        var listing = await db.Listings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Entity.Listing", id);
        currentUser.EnsureCanDelete(listing);
        db.Listings.Remove(listing); // soft delete (interceptor)
        await db.SaveChangesAsync(ct);
    }

    public async Task<ListingStatusDto> SubmitAsync(Guid id, CancellationToken ct)
    {
        var listing = await db.Listings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Entity.Listing", id);
        currentUser.EnsureCanManage(listing);

        if (!await db.ListingMedia.AnyAsync(m => m.ListingId == id && m.MediaType == MediaType.Image, ct))
            throw new BusinessRuleException("Listing.NoPhotos");

        await EnsureQuotaAsync(listing, ct);
        listing.SubmitForReview();
        await db.SaveChangesAsync(ct);

        await RunFraudCheckAsync(listing, ct);
        return new ListingStatusDto(listing.Id, listing.Status, listing.ExpiresAt, null);
    }

    public async Task<ListingStatusDto> ChangeStatusAsync(Guid id, ListingStatus status, CancellationToken ct)
    {
        var listing = await db.Listings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Entity.Listing", id);
        currentUser.EnsureCanManage(listing);

        switch (status)
        {
            case ListingStatus.Sold: listing.MarkSold(); break;
            case ListingStatus.Rented: listing.MarkRented(); break;
            default: throw new BusinessRuleException("Validation.InvalidStatus");
        }

        await db.SaveChangesAsync(ct);
        return new ListingStatusDto(listing.Id, listing.Status, listing.ExpiresAt, null);
    }

    public async Task<ListingStatusDto> RenewAsync(Guid id, CancellationToken ct)
    {
        var listing = await db.Listings.FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Entity.Listing", id);
        currentUser.EnsureCanManage(listing);

        if (listing.Status != ListingStatus.Published) await EnsureQuotaAsync(listing, ct);
        listing.Renew(Now, _o.DurationDays, _o.RenewWindowDays);
        await db.SaveChangesAsync(ct);
        return new ListingStatusDto(listing.Id, listing.Status, listing.ExpiresAt, null);
    }

    public async Task<ContactInfoDto> RevealContactAsync(Guid id, ContactChannel channel, CancellationToken ct)
    {
        var info = await db.Listings.AsNoTracking()
            .Where(x => x.Id == id && x.Status == ListingStatus.Published)
            .Select(x => new
            {
                x.Owner.PhoneNumber,
                x.Owner.WhatsAppNumber,
                x.Owner.FullName,
                AgencyPhone = x.Agency != null ? x.Agency.PhoneNumber : null,
                AgencyWhatsApp = x.Agency != null ? x.Agency.WhatsAppNumber : null
            })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Entity.Listing", id);

        var phone = info.PhoneNumber ?? info.AgencyPhone;
        var whatsApp = info.WhatsAppNumber ?? info.AgencyWhatsApp ?? phone;
        if (phone is null && whatsApp is null) throw new BusinessRuleException("Listing.ContactUnavailable");

        await db.Listings.Where(x => x.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.ContactCount, x => x.ContactCount + 1), ct);

        return channel == ContactChannel.WhatsApp
            ? new ContactInfoDto(null, whatsApp, info.FullName)
            : new ContactInfoDto(phone, whatsApp, info.FullName);
    }

    // ---------------- Queries ----------------

    public async Task<ListingEditDto> GetForEditAsync(Guid id, CancellationToken ct)
    {
        var listing = await db.Listings.AsNoTracking()
            .Include(x => x.Amenities)
            .Include(x => x.Media.OrderBy(m => m.SortOrder))
            .FirstOrDefaultAsync(x => x.Id == id, ct) ?? throw new NotFoundException("Entity.Listing", id);
        currentUser.EnsureCanManage(listing);

        var rejectionReason = listing.Status == ListingStatus.Rejected
            ? await db.ListingModerationLogs.Where(m => m.ListingId == id).OrderByDescending(m => m.CreatedAt)
                .Select(m => m.Reason).FirstOrDefaultAsync(ct)
            : null;

        return new ListingEditDto
        {
            Id = listing.Id,
            ReferenceNumber = listing.ReferenceNumber,
            Slug = listing.Slug,
            Status = listing.Status,
            RejectionReason = rejectionReason,
            PublishedAt = listing.PublishedAt,
            ExpiresAt = listing.ExpiresAt,
            Data = ToRequest(listing),
            Media = listing.Media.Select(MediaService.ToDto).ToList()
        };
    }

    public async Task<ListingDetailsDto> GetByIdAsync(Guid id, CancellationToken ct)
    {
        var dto = await db.Listings.AsNoTracking()
            .Where(x => x.Id == id)
            .Select(ListingProjections.Details(Lang.IsArabic, Now))
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Entity.Listing", id);

        var isOwner = currentUser.UserId == dto.OwnerId;
        if (dto.Status != ListingStatus.Published && !isOwner && !currentUser.IsStaff())
            throw new NotFoundException("Entity.Listing", id);

        dto.IsOwner = isOwner;
        if (dto is { HideExactLocation: true, Location: not null } && !isOwner)
        {
            var fuzzed = new GeoCoordinate(dto.Location.Lat, dto.Location.Lng).Fuzz(dto.Id);
            dto.Location = new GeoPointDto(Math.Round(fuzzed.Latitude, 5), Math.Round(fuzzed.Longitude, 5));
            dto.IsLocationApproximate = true;
        }

        if (currentUser.UserId is { } uid)
            dto.IsFavorite = await db.Favorites.AnyAsync(f => f.UserId == uid && f.ListingId == id, ct);

        ListingProjections.FillSyp(dto.Price, await rates.GetUsdToSypRateAsync(ct));

        if (dto.Status == ListingStatus.Published && !isOwner)
            viewCounter.RegisterView(id, currentUser.UserId?.ToString() ?? currentUser.IpAddress ?? "anonymous");

        return dto;
    }

    /// <summary>Slug format: "{referenceNumber}-{text}". Only the number is used; the text is cosmetic (SEO).</summary>
    public async Task<ListingDetailsDto> GetBySlugAsync(string slug, CancellationToken ct)
    {
        var numberPart = slug.Split('-', 2)[0];
        if (!long.TryParse(numberPart, out var reference)) throw new NotFoundException("Entity.Listing", slug);

        var id = await db.Listings.AsNoTracking().Where(x => x.ReferenceNumber == reference).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(ct)
                 ?? throw new NotFoundException("Entity.Listing", slug);
        return await GetByIdAsync(id, ct);
    }

    public async Task<PagedResult<MyListingDto>> GetMineAsync(ListingStatus? status, PaginationParams paging, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var query = db.Listings.AsNoTracking().Where(x => x.OwnerId == userId);
        if (status.HasValue) query = query.Where(x => x.Status == status);

        var page = await query.OrderByDescending(x => x.CreatedAt)
            .Select(ListingProjections.Mine(Lang.IsArabic, Now))
            .ToPagedResultAsync(paging, ct);

        foreach (var item in page.Items)
            item.CanRenew = item.Status is ListingStatus.Expired or ListingStatus.Rented ||
                            (item.Status == ListingStatus.Published && item.ExpiresAt - Now <= TimeSpan.FromDays(_o.RenewWindowDays));

        await ListingProjections.FillSypAsync(page.Items.Select(i => i.Price), rates, ct);
        return page;
    }

    public async Task<MyListingsSummaryDto> GetMySummaryAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var counts = await db.Listings.AsNoTracking().Where(x => x.OwnerId == userId)
            .GroupBy(x => x.Status).Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        int C(ListingStatus s) => counts.GetValueOrDefault(s);
        var limit = await GetActiveLimitAsync(userId, ct);
        return new MyListingsSummaryDto(C(ListingStatus.Draft), C(ListingStatus.PendingReview), C(ListingStatus.Published),
            C(ListingStatus.Rejected), C(ListingStatus.Sold), C(ListingStatus.Rented), C(ListingStatus.Expired), limit ?? -1);
    }

    public async Task<IReadOnlyList<ListingCardDto>> GetSimilarAsync(Guid id, int take, CancellationToken ct)
    {
        var source = await db.Listings.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.CityId, x.PropertyTypeId, x.OfferType, x.RentPeriod, x.PriceInUsd })
            .FirstOrDefaultAsync(ct) ?? throw new NotFoundException("Entity.Listing", id);

        var tolerance = source.PriceInUsd * _o.SimilarPriceTolerancePercent / 100m;
        var (min, max) = (source.PriceInUsd - tolerance, source.PriceInUsd + tolerance);

        // Served by IX_Listings_Search_City (CityId, OfferType, PropertyTypeId, PriceInUsd).
        var items = await db.Listings.AsNoTracking()
            .Where(x => x.Status == ListingStatus.Published && x.Id != id &&
                        x.CityId == source.CityId && x.OfferType == source.OfferType &&
                        x.PropertyTypeId == source.PropertyTypeId && x.RentPeriod == source.RentPeriod &&
                        x.PriceInUsd >= min && x.PriceInUsd <= max)
            .OrderBy(x => x.PriceInUsd > source.PriceInUsd ? x.PriceInUsd - source.PriceInUsd : source.PriceInUsd - x.PriceInUsd)
            .Take(Math.Clamp(take, 1, 20))
            .Select(ListingProjections.Card(Lang.IsArabic, Now))
            .ToListAsync(ct);

        await ListingProjections.FillSypAsync(items.Select(i => i.Price), rates, ct);
        return items;
    }

    // ---------------- Helpers ----------------

    /// <summary>Validates references and copies the request onto the entity (explicit mapping: this is core business data).</summary>
    private async Task ApplyAsync(Listing listing, ListingUpsertRequest r, CancellationToken ct)
    {
        var propertyType = await db.PropertyTypes.AsNoTracking().FirstOrDefaultAsync(p => p.Id == r.PropertyTypeId && p.IsActive, ct)
                           ?? throw new BusinessRuleException("Listing.InvalidPropertyType");

        if (!await db.Cities.AnyAsync(c => c.Id == r.CityId && c.GovernorateId == r.GovernorateId, ct) ||
            (r.NeighborhoodId is { } nb && !await db.Neighborhoods.AnyAsync(n => n.Id == nb && n.CityId == r.CityId, ct)))
            throw new BusinessRuleException("Listing.InvalidLocation");

        if (!await db.Currencies.AnyAsync(c => c.Id == r.CurrencyId && c.IsActive, ct))
            throw new BusinessRuleException("Listing.InvalidCurrency");

        if (r.OwnershipTypeId is { } ot && !await db.OwnershipTypes.AnyAsync(o => o.Id == ot && o.IsActive, ct))
            throw new BusinessRuleException("Listing.InvalidOwnershipType");

        var amenityIds = r.AmenityIds.Distinct().ToList();
        if (amenityIds.Count > 0 && await db.Amenities.CountAsync(a => amenityIds.Contains(a.Id) && a.IsActive, ct) != amenityIds.Count)
            throw new BusinessRuleException("Listing.InvalidAmenities");

        decimal priceInUsd;
        try { priceInUsd = await rates.ToUsdAsync(r.Price, r.CurrencyId, ct); }
        catch (InvalidOperationException) { throw new BusinessRuleException("Listing.NoExchangeRate"); }

        listing.TitleAr = Clean(r.TitleAr);
        listing.TitleEn = Clean(r.TitleEn);
        listing.DescriptionAr = Clean(r.DescriptionAr);
        listing.DescriptionEn = Clean(r.DescriptionEn);
        listing.Slug = Slug.Generate(listing.TitleEn ?? listing.TitleAr);

        listing.PropertyTypeId = r.PropertyTypeId;
        listing.OfferType = r.OfferType;
        listing.RentPeriod = r.OfferType == OfferType.Rent ? r.RentPeriod : null;
        listing.Price = r.Price;
        listing.CurrencyId = r.CurrencyId;
        listing.PriceInUsd = priceInUsd;
        listing.IsNegotiable = r.IsNegotiable;
        listing.AdvancePaymentMonths = r.OfferType == OfferType.Rent ? r.AdvancePaymentMonths : null;

        listing.Area = r.Area;
        listing.PlotArea = r.PlotArea;
        // Property-type rules: land/shops have no rooms, villas/houses have no floor number.
        listing.Bedrooms = propertyType.SupportsRooms ? r.Bedrooms : null;
        listing.Bathrooms = propertyType.SupportsRooms ? r.Bathrooms : null;
        listing.LivingRooms = propertyType.SupportsRooms ? r.LivingRooms : null;
        listing.Floor = propertyType.SupportsFloors ? r.Floor : null;
        listing.TotalFloors = r.TotalFloors;
        listing.BuildYear = r.BuildYear;
        listing.Direction = r.Direction;
        listing.Finishing = r.Finishing;
        listing.Furnishing = r.Furnishing;

        listing.OwnershipTypeId = r.OwnershipTypeId;
        listing.ElectricityHours = r.ElectricityHours;
        listing.PowerBackup = r.PowerBackup;
        listing.WaterSource = r.WaterSource;

        listing.GovernorateId = r.GovernorateId;
        listing.CityId = r.CityId;
        listing.NeighborhoodId = r.NeighborhoodId;
        listing.AddressDetails = Clean(r.AddressDetails);
        listing.Location = r.Location is null ? null : new GeoCoordinate(r.Location.Lat, r.Location.Lng).ToPoint();
        listing.HideExactLocation = r.HideExactLocation;
        listing.VirtualTourUrl = Clean(r.VirtualTourUrl);

        // Replace amenities (join rows are hard-deleted / re-added).
        var toRemove = listing.Amenities.Where(a => !amenityIds.Contains(a.AmenityId)).ToList();
        foreach (var a in toRemove) listing.Amenities.Remove(a);
        foreach (var aid in amenityIds.Where(aid => listing.Amenities.All(a => a.AmenityId != aid)))
            listing.Amenities.Add(new ListingAmenity { AmenityId = aid }); // ListingId set by EF navigation fix-up
    }

    private static ListingUpsertRequest ToRequest(Listing x) => new()
    {
        TitleAr = x.TitleAr, TitleEn = x.TitleEn, DescriptionAr = x.DescriptionAr, DescriptionEn = x.DescriptionEn,
        PropertyTypeId = x.PropertyTypeId, OfferType = x.OfferType, RentPeriod = x.RentPeriod,
        Price = x.Price, CurrencyId = x.CurrencyId, IsNegotiable = x.IsNegotiable, AdvancePaymentMonths = x.AdvancePaymentMonths,
        Area = x.Area, PlotArea = x.PlotArea, Bedrooms = x.Bedrooms, Bathrooms = x.Bathrooms, LivingRooms = x.LivingRooms,
        Floor = x.Floor, TotalFloors = x.TotalFloors, BuildYear = x.BuildYear, Direction = x.Direction,
        Finishing = x.Finishing, Furnishing = x.Furnishing, OwnershipTypeId = x.OwnershipTypeId,
        ElectricityHours = x.ElectricityHours, PowerBackup = x.PowerBackup, WaterSource = x.WaterSource,
        GovernorateId = x.GovernorateId, CityId = x.CityId, NeighborhoodId = x.NeighborhoodId, AddressDetails = x.AddressDetails,
        Location = x.Location is null ? null : new GeoPointDto(x.Location.Y, x.Location.X),
        HideExactLocation = x.HideExactLocation, VirtualTourUrl = x.VirtualTourUrl,
        AmenityIds = x.Amenities.Select(a => a.AmenityId).ToList()
    };

    /// <summary>Fields whose change requires moderation of a published listing.</summary>
    /// <remarks>
    /// Decimals are normalized: SQL returns 150.00 for decimal(10,2) while a request may send 150 — same value, different text.
    /// </remarks>
    private static string ContentSignature(Listing x) => string.Join('|',
        x.TitleAr, x.TitleEn, x.DescriptionAr, x.DescriptionEn, x.PropertyTypeId, x.OfferType, x.RentPeriod,
        N(x.Area), N(x.PlotArea), x.Bedrooms, x.Bathrooms, x.LivingRooms, x.Floor, x.TotalFloors, x.OwnershipTypeId,
        x.GovernorateId, x.CityId, x.NeighborhoodId, x.AddressDetails,
        x.Location?.X.ToString("R", CultureInfo.InvariantCulture), x.Location?.Y.ToString("R", CultureInfo.InvariantCulture),
        x.VirtualTourUrl);

    private static string? N(decimal? value) => value?.ToString("0.##########", CultureInfo.InvariantCulture);

    private async Task EnsureQuotaAsync(Listing listing, CancellationToken ct)
    {
        var limit = await GetActiveLimitAsync(listing.OwnerId, ct);
        if (limit is null) return;

        var active = await db.Listings.CountAsync(x => x.OwnerId == listing.OwnerId && x.Id != listing.Id &&
                                                      ListingStateMachine.ActiveStatuses.Contains(x.Status), ct);
        if (active >= limit) throw new BusinessRuleException("Listing.QuotaExceeded", limit.Value);
    }

    /// <summary>Active subscription plan limit (null = unlimited), otherwise the free limit.</summary>
    private async Task<int?> GetActiveLimitAsync(Guid userId, CancellationToken ct)
    {
        var now = Now;
        var agencyId = await db.Users.Where(u => u.Id == userId).Select(u => u.AgencyId).FirstOrDefaultAsync(ct);

        var plan = await db.UserSubscriptions.AsNoTracking()
            .Where(s => (s.UserId == userId || (agencyId != null && s.AgencyId == agencyId)) &&
                        s.Status == SubscriptionStatus.Active && s.EndsAt > now)
            .OrderByDescending(s => s.EndsAt)
            .Select(s => new { s.Plan.MaxActiveListings })
            .FirstOrDefaultAsync(ct);

        return plan is null ? _o.FreeActiveListingsLimit : plan.MaxActiveListings;
    }

    private async Task RunFraudCheckAsync(Listing listing, CancellationToken ct)
    {
        var analysis = await fraudDetector.AnalyzeAsync(listing.Id, ct);
        if (analysis is null) return;

        db.FraudChecks.Add(new FraudCheck
        {
            ListingId = listing.Id,
            UserId = listing.OwnerId,
            RiskScore = analysis.RiskScore,
            RiskLevel = analysis.RiskLevel,
            Decision = analysis.Decision,
            SignalsJson = analysis.SignalsJson,
            DuplicateOfListingId = analysis.DuplicateOfListingId,
            ModelVersion = analysis.ModelVersion,
            CheckedAt = Now
        });
        listing.FraudRiskLevel = analysis.RiskLevel;

        if (analysis.Decision == FraudDecision.AutoRejected)
        {
            listing.Reject();
            db.ListingModerationLogs.Add(new ListingModerationLog
            {
                ListingId = listing.Id, FromStatus = ListingStatus.PendingReview, ToStatus = ListingStatus.Rejected,
                Decision = ModerationDecision.Rejected, Reason = "Automatic fraud detection"
            });
        }

        await db.SaveChangesAsync(ct);
    }

    private static string? Clean(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
