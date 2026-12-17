using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Features.Search;

public interface ISearchService
{
    Task<PagedResult<ListingCardDto>> SearchAsync(SearchListingsQuery query, CancellationToken ct);
    Task<SearchCountDto> CountAsync(SearchListingsQuery query, CancellationToken ct);
    Task<MapPointsResult> GetMapPointsAsync(SearchListingsQuery query, CancellationToken ct);
}

/// <summary>
/// Read-only search. Performance rules: AsNoTracking, projection to DTOs (no entity materialization),
/// filtered composite indexes for the main paths, spatial index for radius/bbox, full-text for q.
/// </summary>
public sealed class SearchService(
    IApplicationDbContext db,
    IExchangeRateService rates,
    IListingTextSearch textSearch,
    ICurrentUserService currentUser,
    IOptions<ListingOptions> listingOptions,
    TimeProvider clock) : ISearchService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<PagedResult<ListingCardDto>> SearchAsync(SearchListingsQuery query, CancellationToken ct)
    {
        var rate = await rates.GetUsdToSypRateAsync(ct);
        var filtered = ListingFilterBuilder.Apply(db.Listings.AsNoTracking(), query, Now, rate, textSearch);
        var sorted = ListingFilterBuilder.ApplySort(filtered, query, Now);

        var page = await sorted
            .Select(ListingProjections.Card(Lang.IsArabic, Now, ListingFilterBuilder.Origin(query)))
            .ToPagedResultAsync(query, ct);

        foreach (var item in page.Items) ListingProjections.FillSyp(item.Price, rate);
        await MarkFavoritesAsync(page.Items, ct);
        return page;
    }

    public async Task<SearchCountDto> CountAsync(SearchListingsQuery query, CancellationToken ct)
    {
        var rate = await rates.GetUsdToSypRateAsync(ct);
        var count = await ListingFilterBuilder.Apply(db.Listings.AsNoTracking(), query, Now, rate, textSearch).CountAsync(ct);
        return new SearchCountDto(count);
    }

    public async Task<MapPointsResult> GetMapPointsAsync(SearchListingsQuery query, CancellationToken ct)
    {
        var limit = listingOptions.Value.MaxMapPoints;
        var rate = await rates.GetUsdToSypRateAsync(ct);

        var rows = await ListingFilterBuilder.Apply(db.Listings.AsNoTracking(), query, Now, rate, textSearch)
            .Where(x => x.Location != null)
            .OrderByDescending(x => x.FeaturedUntil != null && x.FeaturedUntil > Now)
            .ThenByDescending(x => x.PublishedAt)
            .Take(limit + 1)
            .Select(x => new
            {
                x.Id, Lat = x.Location!.Y, Lng = x.Location.X, x.Price, Currency = x.Currency.Code, x.PriceInUsd, x.HideExactLocation
            })
            .ToListAsync(ct);

        var points = rows.Take(limit).Select(r =>
        {
            if (!r.HideExactLocation) return new MapPointDto(r.Id, r.Lat, r.Lng, r.Price, r.Currency, r.PriceInUsd, false);
            var fuzzed = new GeoCoordinate(r.Lat, r.Lng).Fuzz(r.Id);
            return new MapPointDto(r.Id, Math.Round(fuzzed.Latitude, 5), Math.Round(fuzzed.Longitude, 5), r.Price, r.Currency, r.PriceInUsd, true);
        }).ToList();

        return new MapPointsResult(points, rows.Count > limit);
    }

    private async Task MarkFavoritesAsync(IReadOnlyList<ListingCardDto> items, CancellationToken ct)
    {
        if (currentUser.UserId is not { } uid || items.Count == 0) return;
        var ids = items.Select(i => i.Id).ToList();
        var favorites = await db.Favorites.AsNoTracking()
            .Where(f => f.UserId == uid && ids.Contains(f.ListingId))
            .Select(f => f.ListingId).ToListAsync(ct);
        var set = favorites.ToHashSet();
        foreach (var item in items) item.IsFavorite = set.Contains(item.Id);
    }
}
