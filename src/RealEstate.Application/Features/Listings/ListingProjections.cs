using System.Linq.Expressions;
using NetTopologySuite.Geometries;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Listings;

/// <summary>
/// Hand-written projections (translated to SQL by EF Core): only the needed columns are read,
/// and localized names are chosen in SQL with CASE on a parameter.
/// </summary>
public static class ListingProjections
{
    public const string Usd = "USD";
    public const string Syp = "SYP";

    public static Expression<Func<Listing, ListingCardDto>> Card(bool ar, DateTime now, Point? origin = null) => x => new ListingCardDto
    {
        Id = x.Id,
        ReferenceNumber = x.ReferenceNumber,
        Slug = x.Slug,
        Title = ar ? x.TitleAr ?? x.TitleEn : x.TitleEn ?? x.TitleAr,
        ThumbnailUrl = x.Media.Where(m => m.IsPrimary).Select(m => m.ThumbnailUrl ?? m.Url).FirstOrDefault(),
        PhotoCount = x.Media.Count(m => m.MediaType == MediaType.Image),
        Price = new PriceDto
        {
            Amount = x.Price,
            Currency = x.Currency.Code,
            AmountUsd = x.PriceInUsd,
            AmountSyp = x.Currency.Code == Syp ? x.Price : null
        },
        OfferType = x.OfferType,
        RentPeriod = x.RentPeriod,
        PropertyType = ar ? x.PropertyType.NameAr : x.PropertyType.NameEn,
        Area = x.Area,
        Bedrooms = x.Bedrooms,
        Bathrooms = x.Bathrooms,
        City = ar ? x.City.NameAr : x.City.NameEn,
        Neighborhood = x.Neighborhood == null ? null : ar ? x.Neighborhood.NameAr : x.Neighborhood.NameEn,
        IsFeatured = x.FeaturedUntil != null && x.FeaturedUntil > now,
        IsVerifiedAdvertiser = x.Owner.VerificationStatus == VerificationStatus.Verified ||
                               (x.Agency != null && x.Agency.VerificationStatus == VerificationStatus.Verified),
        PublishedAt = x.PublishedAt,
        DistanceKm = origin == null || x.Location == null ? null : x.Location.Distance(origin) / 1000d
    };

    public static Expression<Func<Listing, MyListingDto>> Mine(bool ar, DateTime now) => x => new MyListingDto
    {
        Id = x.Id,
        ReferenceNumber = x.ReferenceNumber,
        Slug = x.Slug,
        Title = ar ? x.TitleAr ?? x.TitleEn : x.TitleEn ?? x.TitleAr,
        ThumbnailUrl = x.Media.Where(m => m.IsPrimary).Select(m => m.ThumbnailUrl ?? m.Url).FirstOrDefault(),
        Price = new PriceDto
        {
            Amount = x.Price, Currency = x.Currency.Code, AmountUsd = x.PriceInUsd,
            AmountSyp = x.Currency.Code == Syp ? x.Price : null
        },
        OfferType = x.OfferType,
        Status = x.Status,
        RejectionReason = x.Status == ListingStatus.Rejected
            ? x.ModerationLogs.OrderByDescending(m => m.CreatedAt).Select(m => m.Reason).FirstOrDefault()
            : null,
        CreatedAt = x.CreatedAt,
        PublishedAt = x.PublishedAt,
        ExpiresAt = x.ExpiresAt,
        IsFeatured = x.FeaturedUntil != null && x.FeaturedUntil > now,
        ViewCount = x.ViewCount,
        FavoriteCount = x.FavoriteCount,
        ContactCount = x.ContactCount
    };

    public static Expression<Func<Listing, ListingDetailsDto>> Details(bool ar, DateTime now) => x => new ListingDetailsDto
    {
        Id = x.Id,
        ReferenceNumber = x.ReferenceNumber,
        Slug = x.Slug,
        Title = ar ? x.TitleAr ?? x.TitleEn : x.TitleEn ?? x.TitleAr,
        Description = ar ? x.DescriptionAr ?? x.DescriptionEn : x.DescriptionEn ?? x.DescriptionAr,
        PropertyType = new LookupItemDto(x.PropertyTypeId, ar ? x.PropertyType.NameAr : x.PropertyType.NameEn, x.PropertyType.Icon),
        OfferType = x.OfferType,
        RentPeriod = x.RentPeriod,
        Price = new PriceDto
        {
            Amount = x.Price, Currency = x.Currency.Code, AmountUsd = x.PriceInUsd,
            AmountSyp = x.Currency.Code == Syp ? x.Price : null
        },
        IsNegotiable = x.IsNegotiable,
        AdvancePaymentMonths = x.AdvancePaymentMonths,
        Status = x.Status,
        PublishedAt = x.PublishedAt,
        ExpiresAt = x.ExpiresAt,
        IsFeatured = x.FeaturedUntil != null && x.FeaturedUntil > now,
        ViewCount = x.ViewCount,
        FavoriteCount = x.FavoriteCount,
        Area = x.Area,
        PlotArea = x.PlotArea,
        Bedrooms = x.Bedrooms,
        Bathrooms = x.Bathrooms,
        LivingRooms = x.LivingRooms,
        Floor = x.Floor,
        TotalFloors = x.TotalFloors,
        BuildYear = x.BuildYear,
        Direction = x.Direction,
        Finishing = x.Finishing,
        Furnishing = x.Furnishing,
        OwnershipType = x.OwnershipType == null ? null
            : new LookupItemDto(x.OwnershipType.Id, ar ? x.OwnershipType.NameAr : x.OwnershipType.NameEn, null),
        ElectricityHours = x.ElectricityHours,
        PowerBackup = x.PowerBackup,
        WaterSource = x.WaterSource,
        Governorate = new LookupItemDto(x.GovernorateId, ar ? x.Governorate.NameAr : x.Governorate.NameEn, null),
        City = new LookupItemDto(x.CityId, ar ? x.City.NameAr : x.City.NameEn, null),
        Neighborhood = x.Neighborhood == null ? null
            : new LookupItemDto(x.Neighborhood.Id, ar ? x.Neighborhood.NameAr : x.Neighborhood.NameEn, null),
        AddressDetails = x.AddressDetails,
        Location = x.Location == null ? null : new GeoPointDto(x.Location.Y, x.Location.X),
        VirtualTourUrl = x.VirtualTourUrl,
        PriceIndicator = x.PriceIndicator,
        Amenities = x.Amenities
            .OrderBy(a => a.Amenity.SortOrder)
            .Select(a => new AmenityDto(a.AmenityId, ar ? a.Amenity.NameAr : a.Amenity.NameEn, a.Amenity.Icon, a.Amenity.Category))
            .ToList(),
        Media = x.Media
            .OrderBy(m => m.SortOrder)
            .Select(m => new Media.MediaDto(m.Id, m.MediaType, m.Url, m.MediumUrl, m.ThumbnailUrl, m.SortOrder, m.IsPrimary, m.Width, m.Height))
            .ToList(),
        Owner = new OwnerSummaryDto
        {
            Id = x.Owner.Id,
            FullName = x.Owner.FullName,
            AvatarUrl = x.Owner.ProfileImageUrl,
            AccountType = x.Owner.AccountType,
            IsVerified = x.Owner.VerificationStatus == VerificationStatus.Verified,
            RatingAverage = x.Owner.RatingAverage,
            RatingCount = x.Owner.RatingCount,
            MemberSince = x.Owner.CreatedAt
        },
        Agency = x.Agency == null ? null : new AgencySummaryDto(
            x.Agency.Id, ar ? x.Agency.NameAr : x.Agency.NameEn, x.Agency.Slug, x.Agency.LogoUrl,
            x.Agency.VerificationStatus == VerificationStatus.Verified),
        OwnerId = x.OwnerId,
        HideExactLocation = x.HideExactLocation
    };

    /// <summary>Fills the SYP equivalent of USD prices with the current parallel-market rate.</summary>
    public static void FillSyp(PriceDto price, decimal? usdToSyp)
    {
        if (price.AmountSyp is null && usdToSyp is { } rate)
            price.AmountSyp = Math.Round(price.AmountUsd * rate, 0, MidpointRounding.AwayFromZero);
    }

    public static async Task FillSypAsync(IEnumerable<PriceDto> prices, IExchangeRateService rates, CancellationToken ct)
    {
        var rate = await rates.GetUsdToSypRateAsync(ct);
        foreach (var p in prices) FillSyp(p, rate);
    }
}
