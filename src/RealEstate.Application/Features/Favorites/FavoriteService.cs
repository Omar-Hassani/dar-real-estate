using Microsoft.EntityFrameworkCore;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Pagination;
using RealEstate.Application.Features.Listings;
using RealEstate.Domain.Entities.Interaction;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Favorites;

public sealed class FavoriteDto
{
    public ListingCardDto Listing { get; init; } = default!;
    public DateTime SavedAt { get; init; }
    public decimal? PriceAtSave { get; init; }
    /// <summary>True when the current price is lower than when it was saved.</summary>
    public bool PriceDropped { get; init; }
    /// <summary>False when the listing was sold / rented / expired after saving.</summary>
    public bool IsAvailable { get; init; }
}

public interface IFavoriteService
{
    Task<PagedResult<FavoriteDto>> GetAsync(PaginationParams paging, CancellationToken ct);
    Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken ct);
    Task AddAsync(Guid listingId, CancellationToken ct);
    Task RemoveAsync(Guid listingId, CancellationToken ct);
}

public sealed class FavoriteService(
    IApplicationDbContext db,
    ICurrentUserService currentUser,
    IExchangeRateService rates,
    TimeProvider clock) : IFavoriteService
{
    public async Task<PagedResult<FavoriteDto>> GetAsync(PaginationParams paging, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var now = clock.GetUtcNow().UtcDateTime;

        // 1) one page of favorites (favorites of deleted listings disappear through the Listing query filter)
        var page = await db.Favorites.AsNoTracking()
            .Where(f => f.UserId == userId)
            .OrderByDescending(f => f.CreatedAt)
            .Select(f => new { f.ListingId, f.CreatedAt, f.PriceAtSave, f.Listing.Price, f.Listing.Status })
            .ToPagedResultAsync(paging, ct);

        // 2) the cards of that page in one SQL projection
        var ids = page.Items.Select(i => i.ListingId).ToList();
        var cards = await db.Listings.AsNoTracking()
            .Where(x => ids.Contains(x.Id))
            .Select(ListingProjections.Card(Lang.IsArabic, now))
            .ToDictionaryAsync(c => c.Id, ct);

        var result = page.Map(x => new FavoriteDto
        {
            Listing = cards[x.ListingId],
            SavedAt = x.CreatedAt,
            PriceAtSave = x.PriceAtSave,
            PriceDropped = x.PriceAtSave is { } saved && x.Price < saved,
            IsAvailable = x.Status == ListingStatus.Published
        });

        await ListingProjections.FillSypAsync(result.Items.Select(i => i.Listing.Price), rates, ct);
        foreach (var item in result.Items) item.Listing.IsFavorite = true;
        return result;
    }

    public async Task<IReadOnlyList<Guid>> GetIdsAsync(CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        return await db.Favorites.AsNoTracking().Where(f => f.UserId == userId).Select(f => f.ListingId).ToListAsync(ct);
    }

    /// <summary>Idempotent: adding an existing favorite is a no-op.</summary>
    public async Task AddAsync(Guid listingId, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        if (await db.Favorites.AnyAsync(f => f.UserId == userId && f.ListingId == listingId, ct)) return;

        var listing = await db.Listings.AsNoTracking()
            .Where(x => x.Id == listingId && x.Status == ListingStatus.Published)
            .Select(x => new { x.Price })
            .FirstOrDefaultAsync(ct) ?? throw new BusinessRuleException("Favorite.ListingNotAvailable");

        db.Favorites.Add(new Favorite { UserId = userId, ListingId = listingId, PriceAtSave = listing.Price });
        await db.SaveChangesAsync(ct);

        await db.Listings.Where(x => x.Id == listingId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.FavoriteCount, x => x.FavoriteCount + 1), ct);
    }

    public async Task RemoveAsync(Guid listingId, CancellationToken ct)
    {
        var userId = currentUser.RequireUserId();
        var favorite = await db.Favorites.FirstOrDefaultAsync(f => f.UserId == userId && f.ListingId == listingId, ct);
        if (favorite is null) return;

        db.Favorites.Remove(favorite);
        await db.SaveChangesAsync(ct);

        await db.Listings.Where(x => x.Id == listingId && x.FavoriteCount > 0)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.FavoriteCount, x => x.FavoriteCount - 1), ct);
    }
}
