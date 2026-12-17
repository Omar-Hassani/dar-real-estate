using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using RealEstate.Application.Common.Caching;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Lookups;

public sealed record PropertyTypeDto(int Id, string Name, string Slug, string? Icon, bool IsResidential, bool SupportsRooms, bool SupportsFloors);
public sealed record AmenityItemDto(int Id, string Name, string Slug, string? Icon);
public sealed record AmenityGroupDto(AmenityCategory Category, IReadOnlyList<AmenityItemDto> Items);
public sealed record SimpleLookupDto(int Id, string Name, string Slug, string? Description);
public sealed record CurrencyDto(int Id, string Code, string Name, string Symbol, byte DecimalPlaces, bool IsBase);
public sealed record ReportReasonDto(int Id, string Name, bool AppliesToListing, bool AppliesToUser);

/// <summary>Everything the Angular app needs at startup, in one cached call.</summary>
public sealed record LookupsBundleDto(
    IReadOnlyList<PropertyTypeDto> PropertyTypes,
    IReadOnlyList<AmenityGroupDto> Amenities,
    IReadOnlyList<SimpleLookupDto> OwnershipTypes,
    IReadOnlyList<CurrencyDto> Currencies,
    IReadOnlyList<ReportReasonDto> ReportReasons);

public interface ILookupService
{
    Task<LookupsBundleDto> GetAllAsync(CancellationToken ct);
}

public sealed class LookupService(IApplicationDbContext db, HybridCache cache) : ILookupService
{
    private static readonly HybridCacheEntryOptions Options = new() { Expiration = TimeSpan.FromHours(12), LocalCacheExpiration = TimeSpan.FromHours(12) };
    private static readonly string[] Tags = [CacheKeys.LookupsTag];

    public async Task<LookupsBundleDto> GetAllAsync(CancellationToken ct) =>
        await cache.GetOrCreateAsync(CacheKeys.LookupsBundle, LoadAsync, Options, Tags, ct);

    private async ValueTask<LookupsBundleDto> LoadAsync(CancellationToken ct)
    {
        var ar = Lang.IsArabic;

        var propertyTypes = await db.PropertyTypes.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.SortOrder)
            .Select(x => new PropertyTypeDto(x.Id, ar ? x.NameAr : x.NameEn, x.Slug, x.Icon, x.IsResidential, x.SupportsRooms, x.SupportsFloors))
            .ToListAsync(ct);

        var amenities = await db.Amenities.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.SortOrder)
            .Select(x => new { x.Category, Item = new AmenityItemDto(x.Id, ar ? x.NameAr : x.NameEn, x.Slug, x.Icon) })
            .ToListAsync(ct);

        var ownership = await db.OwnershipTypes.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.SortOrder)
            .Select(x => new SimpleLookupDto(x.Id, ar ? x.NameAr : x.NameEn, x.Slug, ar ? x.DescriptionAr : x.DescriptionEn))
            .ToListAsync(ct);

        var currencies = await db.Currencies.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.SortOrder)
            .Select(x => new CurrencyDto(x.Id, x.Code, ar ? x.NameAr : x.NameEn, ar ? x.SymbolAr : x.SymbolEn, x.DecimalPlaces, x.IsBase))
            .ToListAsync(ct);

        var reasons = await db.ReportReasons.AsNoTracking().Where(x => x.IsActive).OrderBy(x => x.SortOrder)
            .Select(x => new ReportReasonDto(x.Id, ar ? x.NameAr : x.NameEn, x.AppliesToListing, x.AppliesToUser))
            .ToListAsync(ct);

        var groups = amenities.GroupBy(a => a.Category).OrderBy(g => g.Key)
            .Select(g => new AmenityGroupDto(g.Key, g.Select(a => a.Item).ToList())).ToList();

        return new LookupsBundleDto(propertyTypes, groups, ownership, currencies, reasons);
    }
}
