using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using RealEstate.Application.Common.Caching;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Features.Locations;

public sealed record GovernorateDto(int Id, string Name, string Slug, GeoPointDto? Center);
public sealed record CityDto(int Id, int GovernorateId, string Name, string Slug, GeoPointDto? Center);
public sealed record NeighborhoodDto(int Id, int CityId, string Name, string Slug, GeoPointDto? Center);

public enum LocationLevel : byte { Governorate = 1, City = 2, Neighborhood = 3 }

/// <summary>Autocomplete item: FullPath = "المزة، دمشق، دمشق".</summary>
public sealed record LocationSuggestionDto(LocationLevel Level, int Id, string Name, string FullPath, int? GovernorateId, int? CityId);

/// <summary>Result of "pick on map": the administrative units of a point plus a readable address.</summary>
public sealed record ResolvedLocationDto(int? GovernorateId, int? CityId, int? NeighborhoodId, string? Address);

public interface ILocationService
{
    Task<IReadOnlyList<GovernorateDto>> GetGovernoratesAsync(CancellationToken ct);
    Task<IReadOnlyList<CityDto>> GetCitiesAsync(int governorateId, CancellationToken ct);
    Task<IReadOnlyList<NeighborhoodDto>> GetNeighborhoodsAsync(int cityId, CancellationToken ct);
    Task<IReadOnlyList<LocationSuggestionDto>> SearchAsync(string q, CancellationToken ct);
    Task<ResolvedLocationDto> ResolveAsync(double lat, double lng, CancellationToken ct);
}

/// <summary>Reference data cached 24h in HybridCache (per language); the admin invalidates the "locations" tag on change.</summary>
public sealed class LocationService(IApplicationDbContext db, HybridCache cache, IGeocodingService geocoding) : ILocationService
{
    private static readonly HybridCacheEntryOptions Long = new() { Expiration = TimeSpan.FromHours(24), LocalCacheExpiration = TimeSpan.FromHours(24) };
    private static readonly string[] Tags = [CacheKeys.LocationsTag];

    public async Task<IReadOnlyList<GovernorateDto>> GetGovernoratesAsync(CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        return await cache.GetOrCreateAsync(CacheKeys.Governorates, async token =>
            (IReadOnlyList<GovernorateDto>)await db.Governorates.AsNoTracking()
                .Where(g => g.IsActive).OrderBy(g => g.SortOrder)
                .Select(g => new GovernorateDto(g.Id, ar ? g.NameAr : g.NameEn, g.Slug,
                    g.Center == null ? null : new GeoPointDto(g.Center.Y, g.Center.X)))
                .ToListAsync(token), Long, Tags, ct);
    }

    public async Task<IReadOnlyList<CityDto>> GetCitiesAsync(int governorateId, CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        var cities = await cache.GetOrCreateAsync(CacheKeys.Cities(governorateId), async token =>
            (IReadOnlyList<CityDto>)await db.Cities.AsNoTracking()
                .Where(c => c.GovernorateId == governorateId && c.IsActive).OrderBy(c => c.SortOrder)
                .Select(c => new CityDto(c.Id, c.GovernorateId, ar ? c.NameAr : c.NameEn, c.Slug,
                    c.Center == null ? null : new GeoPointDto(c.Center.Y, c.Center.X)))
                .ToListAsync(token), Long, Tags, ct);

        if (cities.Count == 0 && !await db.Governorates.AnyAsync(g => g.Id == governorateId, ct))
            throw new NotFoundException("Entity.Governorate", governorateId);
        return cities;
    }

    public async Task<IReadOnlyList<NeighborhoodDto>> GetNeighborhoodsAsync(int cityId, CancellationToken ct)
    {
        var ar = Lang.IsArabic;
        var items = await cache.GetOrCreateAsync(CacheKeys.Neighborhoods(cityId), async token =>
            (IReadOnlyList<NeighborhoodDto>)await db.Neighborhoods.AsNoTracking()
                .Where(n => n.CityId == cityId && n.IsActive).OrderBy(n => n.SortOrder)
                .Select(n => new NeighborhoodDto(n.Id, n.CityId, ar ? n.NameAr : n.NameEn, n.Slug,
                    n.Center == null ? null : new GeoPointDto(n.Center.Y, n.Center.X)))
                .ToListAsync(token), Long, Tags, ct);

        if (items.Count == 0 && !await db.Cities.AnyAsync(c => c.Id == cityId, ct))
            throw new NotFoundException("Entity.City", cityId);
        return items;
    }

    public async Task<IReadOnlyList<LocationSuggestionDto>> SearchAsync(string q, CancellationToken ct)
    {
        q = q.Trim();
        if (q.Length < 2) return [];
        var ar = Lang.IsArabic;
        const int take = 10;

        var governorates = await db.Governorates.AsNoTracking()
            .Where(g => g.IsActive && (g.NameAr.Contains(q) || g.NameEn.Contains(q)))
            .Select(g => new LocationSuggestionDto(LocationLevel.Governorate, g.Id, ar ? g.NameAr : g.NameEn,
                ar ? g.NameAr : g.NameEn, g.Id, null))
            .Take(take).ToListAsync(ct);

        var cities = await db.Cities.AsNoTracking()
            .Where(c => c.IsActive && (c.NameAr.Contains(q) || c.NameEn.Contains(q)))
            .Select(c => new LocationSuggestionDto(LocationLevel.City, c.Id, ar ? c.NameAr : c.NameEn,
                ar ? c.NameAr + "، " + c.Governorate.NameAr : c.NameEn + ", " + c.Governorate.NameEn, c.GovernorateId, c.Id))
            .Take(take).ToListAsync(ct);

        var neighborhoods = await db.Neighborhoods.AsNoTracking()
            .Where(n => n.IsActive && (n.NameAr.Contains(q) || n.NameEn.Contains(q)))
            .Select(n => new LocationSuggestionDto(LocationLevel.Neighborhood, n.Id, ar ? n.NameAr : n.NameEn,
                ar ? n.NameAr + "، " + n.City.NameAr : n.NameEn + ", " + n.City.NameEn, n.City.GovernorateId, n.CityId))
            .Take(take).ToListAsync(ct);

        // Prefer names that start with the query.
        return governorates.Concat(cities).Concat(neighborhoods)
            .OrderByDescending(s => s.Name.StartsWith(q, StringComparison.OrdinalIgnoreCase))
            .ThenBy(s => s.Level)
            .Take(take)
            .ToList();
    }

    /// <summary>Nearest neighborhood / city centers via the spatial index + reverse geocoding for the address line.</summary>
    public async Task<ResolvedLocationDto> ResolveAsync(double lat, double lng, CancellationToken ct)
    {
        var point = new GeoCoordinate(lat, lng).ToPoint();

        var neighborhood = await db.Neighborhoods.AsNoTracking()
            .Where(n => n.IsActive && n.Center != null && n.Center.IsWithinDistance(point, 3000))
            .OrderBy(n => n.Center!.Distance(point))
            .Select(n => new { n.Id, n.CityId, n.City.GovernorateId })
            .FirstOrDefaultAsync(ct);

        int? cityId = neighborhood?.CityId, governorateId = neighborhood?.GovernorateId;
        if (neighborhood is null)
        {
            var city = await db.Cities.AsNoTracking()
                .Where(c => c.IsActive && c.Center != null && c.Center.IsWithinDistance(point, 30_000))
                .OrderBy(c => c.Center!.Distance(point))
                .Select(c => new { c.Id, c.GovernorateId })
                .FirstOrDefaultAsync(ct);
            cityId = city?.Id;
            governorateId = city?.GovernorateId;
        }

        var address = await geocoding.ReverseAsync(lat, lng, Lang.Current, ct);
        return new ResolvedLocationDto(governorateId, cityId, neighborhood?.Id, address?.DisplayAddress);
    }
}
