using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using RealEstate.API.Contracts;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Favorites;
using RealEstate.Application.Features.Listings;
using RealEstate.Application.Features.SavedSearches;
using RealEstate.Application.Features.Search;

namespace RealEstate.API.Controllers.V1;

/// <summary>Public listing search (only published listings).</summary>
[Route("api/v{version:apiVersion}/search"), AllowAnonymous]
public sealed class SearchController(ISearchService search) : ApiControllerBase
{
    /// <summary>
    /// Advanced search. Arrays repeat the key: ?propertyTypeIds=1&amp;propertyTypeIds=2. Price range is in the selected
    /// currency (USD default, SYP converted with the live parallel-market rate). Sort: Newest | PriceAsc | PriceDesc | Nearest | AreaDesc.
    /// Geo: lat+lng+radiusKm, or minLat/minLng/maxLat/maxLng.
    /// </summary>
    [HttpGet("listings")]
    public async Task<ActionResult<ApiResponse<PagedResult<ListingCardDto>>>> Search([FromQuery] SearchListingsQuery query, CancellationToken ct) =>
        Success(await search.SearchAsync(query, ct));

    /// <summary>Result count only (for "Show 1,234 results" while the user edits filters).</summary>
    [HttpGet("listings/count")]
    public async Task<ActionResult<ApiResponse<SearchCountDto>>> Count([FromQuery] SearchListingsQuery query, CancellationToken ct) =>
        Success(await search.CountAsync(query, ct));

    /// <summary>Lightweight map markers (id, point, price) inside the visible bounding box — max 2000, "truncated" if more.</summary>
    [HttpGet("listings/map")]
    public async Task<ActionResult<ApiResponse<MapPointsResult>>> Map([FromQuery] MapSearchQuery query, CancellationToken ct) =>
        Success(await search.GetMapPointsAsync(query, ct));
}

[Route("api/v{version:apiVersion}/favorites"), Authorize]
public sealed class FavoritesController(IFavoriteService favorites) : ApiControllerBase
{
    /// <summary>My favorites (with price-drop and availability flags).</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<PagedResult<FavoriteDto>>>> Get([FromQuery] PaginationParams paging, CancellationToken ct) =>
        Success(await favorites.GetAsync(paging, ct));

    /// <summary>Ids only — to mark hearts in result lists with one call.</summary>
    [HttpGet("ids")]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<Guid>>>> GetIds(CancellationToken ct) => Success(await favorites.GetIdsAsync(ct));

    /// <summary>Add (idempotent).</summary>
    [HttpPost("{listingId:guid}")]
    public async Task<ActionResult<ApiResponse<object>>> Add(Guid listingId, CancellationToken ct)
    {
        await favorites.AddAsync(listingId, ct);
        return Success("Favorite.Added");
    }

    /// <summary>Remove.</summary>
    [HttpDelete("{listingId:guid}")]
    public async Task<ActionResult<ApiResponse<object>>> Remove(Guid listingId, CancellationToken ct)
    {
        await favorites.RemoveAsync(listingId, ct);
        return Success("Favorite.Removed");
    }
}

[Route("api/v{version:apiVersion}/saved-searches"), Authorize]
public sealed class SavedSearchesController(ISavedSearchService savedSearches) : ApiControllerBase
{
    /// <summary>My saved searches.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<SavedSearchDto>>>> Get(CancellationToken ct) => Success(await savedSearches.GetAsync(ct));

    /// <summary>Save the current filters (max 20) with optional notifications.</summary>
    [HttpPost]
    public async Task<ActionResult<ApiResponse<SavedSearchDto>>> Create(CreateSavedSearchRequest request, CancellationToken ct) =>
        Success(await savedSearches.CreateAsync(request, ct), "SavedSearch.Created");

    /// <summary>Rename / toggle notifications / change frequency.</summary>
    [HttpPatch("{id:guid}")]
    public async Task<ActionResult<ApiResponse<SavedSearchDto>>> Update(Guid id, UpdateSavedSearchRequest request, CancellationToken ct) =>
        Success(await savedSearches.UpdateAsync(id, request, ct));

    /// <summary>Delete.</summary>
    [HttpDelete("{id:guid}")]
    public async Task<ActionResult<ApiResponse<object>>> Delete(Guid id, CancellationToken ct)
    {
        await savedSearches.DeleteAsync(id, ct);
        return Success();
    }
}
