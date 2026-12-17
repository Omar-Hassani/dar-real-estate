using NetTopologySuite.Geometries;
using RealEstate.Domain.Entities.Listings;
using RealEstate.Domain.Enums;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Features.Search;

/// <summary>Provider-specific free-text predicate (SQL Server Full-Text in Infrastructure, simple Contains in tests).</summary>
public interface IListingTextSearch
{
    IQueryable<Listing> Apply(IQueryable<Listing> query, string text);
}

/// <summary>
/// Translates <see cref="SearchListingsQuery"/> into an IQueryable. Pure (no DB access) => unit-testable on in-memory lists,
/// and reused by the saved-search matcher later. Filters are ordered to match the composite indexes
/// (Status, City/Governorate, OfferType, PropertyType, PriceInUsd).
/// </summary>
public static class ListingFilterBuilder
{
    public static IQueryable<Listing> Apply(
        IQueryable<Listing> query,
        SearchListingsQuery f,
        DateTime now,
        decimal? usdToSypRate,
        IListingTextSearch? textSearch = null)
    {
        query = query.Where(x => x.Status == ListingStatus.Published);

        // ---------- location (most selective first) ----------
        if (f.NeighborhoodIds is { Length: > 0 } nbs) query = query.Where(x => x.NeighborhoodId != null && nbs.Contains(x.NeighborhoodId.Value));
        if (f.CityId is { } city) query = query.Where(x => x.CityId == city);
        if (f.GovernorateId is { } gov) query = query.Where(x => x.GovernorateId == gov);

        // ---------- offer ----------
        if (f.OfferType is { } offer) query = query.Where(x => x.OfferType == offer);
        if (f.RentPeriod is { } period) query = query.Where(x => x.RentPeriod == period);
        if (f.PropertyTypeIds is { Length: > 0 } types) query = query.Where(x => types.Contains(x.PropertyTypeId));

        // ---------- price: convert the requested range to USD, filter on the indexed PriceInUsd ----------
        var (minUsd, maxUsd) = ToUsdRange(f, usdToSypRate);
        if (minUsd is { } min) query = query.Where(x => x.PriceInUsd >= min);
        if (maxUsd is { } max) query = query.Where(x => x.PriceInUsd <= max);
        if (f.IsNegotiable is { } neg) query = query.Where(x => x.IsNegotiable == neg);

        // ---------- size ----------
        if (f.MinArea is { } minArea) query = query.Where(x => x.Area >= minArea);
        if (f.MaxArea is { } maxArea) query = query.Where(x => x.Area <= maxArea);
        if (f.MinBedrooms is { } beds) query = query.Where(x => x.Bedrooms >= beds);
        if (f.MinBathrooms is { } baths) query = query.Where(x => x.Bathrooms >= baths);
        if (f.MinFloor is { } minFloor) query = query.Where(x => x.Floor >= minFloor);
        if (f.MaxFloor is { } maxFloor) query = query.Where(x => x.Floor <= maxFloor);

        // ---------- specs ----------
        if (f.MinFinishing is { } fin) query = query.Where(x => x.Finishing >= fin);
        if (f.Furnishing is { } furn) query = query.Where(x => x.Furnishing == furn);
        if (f.OwnershipTypeIds is { Length: > 0 } owns) query = query.Where(x => x.OwnershipTypeId != null && owns.Contains(x.OwnershipTypeId.Value));
        if (f.MinElectricityHours is { } hours) query = query.Where(x => x.ElectricityHours >= hours);

        var power = Combine(f.PowerBackup);
        if (power != PowerBackup.None) query = query.Where(x => (x.PowerBackup & power) == power);
        var water = Combine(f.WaterSource);
        if (water != WaterSource.None) query = query.Where(x => (x.WaterSource & water) == water);

        if (f.AmenityIds is { Length: > 0 } amenities)
            foreach (var amenityId in amenities.Distinct())
                query = query.Where(x => x.Amenities.Any(a => a.AmenityId == amenityId));

        // ---------- other ----------
        if (f.OnlyWithPhotos) query = query.Where(x => x.Media.Any(m => m.MediaType == MediaType.Image));
        if (f.PublishedWithinDays is { } days)
        {
            var since = now.AddDays(-days);
            query = query.Where(x => x.PublishedAt >= since);
        }
        if (f.AgencyId is { } agency) query = query.Where(x => x.AgencyId == agency);
        if (f.OnlyFeatured) query = query.Where(x => x.FeaturedUntil != null && x.FeaturedUntil > now);
        if (f.OnlyVerifiedAdvertisers)
            query = query.Where(x => x.Owner.VerificationStatus == VerificationStatus.Verified ||
                                     (x.Agency != null && x.Agency.VerificationStatus == VerificationStatus.Verified));

        if (!string.IsNullOrWhiteSpace(f.Q) && textSearch is not null)
            query = textSearch.Apply(query, f.Q.Trim());

        // ---------- geo (uses the spatial index) ----------
        if (f.HasBoundingBox)
        {
            var box = GeoCoordinate.BoundingBox(f.MinLat!.Value, f.MinLng!.Value, f.MaxLat!.Value, f.MaxLng!.Value);
            query = query.Where(x => x.Location != null && x.Location.Intersects(box));
        }

        if (f.HasOrigin && f.RadiusKm is { } radius)
        {
            var origin = Origin(f)!;
            var meters = radius * 1000;
            query = query.Where(x => x.Location != null && x.Location.IsWithinDistance(origin, meters));
        }

        return query;
    }

    public static IQueryable<Listing> ApplySort(IQueryable<Listing> query, SearchListingsQuery f, DateTime now)
    {
        var origin = Origin(f);
        return f.Sort switch
        {
            ListingSort.PriceAsc => query.OrderBy(x => x.PriceInUsd).ThenByDescending(x => x.PublishedAt),
            ListingSort.PriceDesc => query.OrderByDescending(x => x.PriceInUsd).ThenByDescending(x => x.PublishedAt),
            ListingSort.AreaDesc => query.OrderByDescending(x => x.Area).ThenByDescending(x => x.PublishedAt),
            ListingSort.Nearest when origin is not null => query.Where(x => x.Location != null).OrderBy(x => x.Location!.Distance(origin)),
            // Newest: currently featured listings first, then by publish date. Id makes paging deterministic.
            _ => query.OrderByDescending(x => x.FeaturedUntil != null && x.FeaturedUntil > now)
                      .ThenByDescending(x => x.PublishedAt)
                      .ThenByDescending(x => x.Id)
        };
    }

    public static Point? Origin(SearchListingsQuery f) =>
        f.HasOrigin ? new GeoCoordinate(f.Lat!.Value, f.Lng!.Value).ToPoint() : null;

    /// <summary>Price range in USD. SYP filters need the parallel-market rate; without one the price filter is ignored.</summary>
    public static (decimal? Min, decimal? Max) ToUsdRange(SearchListingsQuery f, decimal? usdToSypRate)
    {
        if (f.Currency == "SYP")
        {
            if (usdToSypRate is not { } rate || rate <= 0) return (null, null);
            return (f.MinPrice / rate, f.MaxPrice / rate);
        }
        return (f.MinPrice, f.MaxPrice);
    }

    private static T Combine<T>(T[]? flags) where T : struct, Enum =>
        flags is null or { Length: 0 }
            ? default
            : (T)Enum.ToObject(typeof(T), flags.Aggregate(0L, (acc, v) => acc | Convert.ToInt64(v)));
}
