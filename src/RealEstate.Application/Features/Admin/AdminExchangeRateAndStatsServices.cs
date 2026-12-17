using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using RealEstate.Application.Common.Caching;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Domain.Entities.Finance;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Admin;

public interface IListingPriceRecalculator
{
    /// <summary>Recomputes PriceInUsd of every SYP-priced listing with the given rate (set-based batches).</summary>
    Task<int> RecalculateSypListingsAsync(decimal usdToSypMid, CancellationToken ct);
}

public interface IAdminExchangeRateService
{
    Task<IReadOnlyList<AdminRateDto>> GetAsync(ExchangeRateType? type, int days, CancellationToken ct);
    Task<AdminRateDto> SetManualAsync(SetManualRateRequest request, CancellationToken ct);
    Task UnlockAsync(CancellationToken ct);
    Task<bool> SyncNowAsync(CancellationToken ct);
}

public sealed class AdminExchangeRateService(
    IApplicationDbContext db,
    IExchangeRateService rates,
    IExchangeRateSynchronizer synchronizer,
    IListingPriceRecalculator recalculator,
    HybridCache cache,
    TimeProvider clock) : IAdminExchangeRateService
{
    public async Task<IReadOnlyList<AdminRateDto>> GetAsync(ExchangeRateType? type, int days, CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-Math.Clamp(days, 1, 365));
        var q = db.ExchangeRates.AsNoTracking().Where(r => r.Currency.Code == "SYP" && r.EffectiveFrom >= since);
        if (type is { } t) q = q.Where(r => r.RateType == t);

        return await q.OrderByDescending(r => r.EffectiveFrom)
            .Select(r => new AdminRateDto(r.Id, r.RateType, r.BuyRate, r.SellRate, r.MidRate, r.EffectiveFrom,
                r.Source, r.ProviderName, r.LockedUntil, r.Note))
            .Take(1000)
            .ToListAsync(ct);
    }

    /// <summary>Manual parallel-market rate. With LockedUntil the automatic sync is paused until that time.</summary>
    public async Task<AdminRateDto> SetManualAsync(SetManualRateRequest request, CancellationToken ct)
    {
        var sypId = await db.Currencies.Where(c => c.Code == "SYP").Select(c => c.Id).FirstAsync(ct);
        var rate = new ExchangeRate
        {
            CurrencyId = sypId,
            RateType = ExchangeRateType.ParallelMarket,
            BuyRate = request.BuyRate,
            SellRate = request.SellRate,
            MidRate = Math.Round((request.BuyRate + request.SellRate) / 2m, 4),
            EffectiveFrom = clock.GetUtcNow().UtcDateTime,
            Source = ExchangeRateSource.Manual,
            LockedUntil = request.LockedUntil,
            Note = request.Note?.Trim()
        };
        db.ExchangeRates.Add(rate);
        await db.SaveChangesAsync(ct);

        await InvalidateAsync(ct);
        await recalculator.RecalculateSypListingsAsync(rate.MidRate, ct);

        return new AdminRateDto(rate.Id, rate.RateType, rate.BuyRate, rate.SellRate, rate.MidRate, rate.EffectiveFrom,
            rate.Source, rate.ProviderName, rate.LockedUntil, rate.Note);
    }

    public async Task UnlockAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var locked = await db.ExchangeRates.Where(r => r.LockedUntil != null && r.LockedUntil > now).ToListAsync(ct);
        foreach (var r in locked) r.LockedUntil = now;
        await db.SaveChangesAsync(ct);

        await synchronizer.SyncOnceAsync(ct);
        await InvalidateAsync(ct);
    }

    public async Task<bool> SyncNowAsync(CancellationToken ct)
    {
        var stored = await synchronizer.SyncOnceAsync(ct);
        await InvalidateAsync(ct);
        return stored;
    }

    private async Task InvalidateAsync(CancellationToken ct)
    {
        rates.InvalidateCache();
        await cache.RemoveByTagAsync(CacheKeys.RatesTag, ct);
    }
}

public interface IAdminStatsService
{
    Task<AdminStatsDto> GetOverviewAsync(int days, CancellationToken ct);
}

public sealed class AdminStatsService(IApplicationDbContext db, IExchangeRateService rates, TimeProvider clock) : IAdminStatsService
{
    public async Task<AdminStatsDto> GetOverviewAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 365);
        var since = clock.GetUtcNow().UtcDateTime.AddDays(-days);
        var ar = Lang.IsArabic;

        var byStatus = await db.Listings.AsNoTracking().GroupBy(x => x.Status)
            .Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        var newListings = await db.Listings.CountAsync(x => x.CreatedAt >= since, ct);
        var newUsers = await db.Users.CountAsync(u => u.CreatedAt >= since && !u.IsDeleted, ct);
        var totalUsers = await db.Users.CountAsync(u => !u.IsDeleted, ct);
        var openReports = await db.Reports.CountAsync(r => r.Status == ReportStatus.Open || r.Status == ReportStatus.UnderReview, ct);
        var pendingAgencies = await db.Agencies.CountAsync(a => a.VerificationStatus == VerificationStatus.Pending, ct);

        // Group by the key column (translatable), then attach localized names from the small lookup tables.
        var govCounts = await db.Listings.AsNoTracking().Where(x => x.Status == ListingStatus.Published)
            .GroupBy(x => x.GovernorateId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).Take(5).ToListAsync(ct);
        var govNames = await db.Governorates.AsNoTracking()
            .ToDictionaryAsync(g => g.Id, g => ar ? g.NameAr : g.NameEn, ct);
        var topGovernorates = govCounts.Select(x => new CountByNameDto(govNames.GetValueOrDefault(x.Id, "?"), x.Count)).ToList();

        var typeCounts = await db.Listings.AsNoTracking().Where(x => x.Status == ListingStatus.Published)
            .GroupBy(x => x.PropertyTypeId)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).Take(5).ToListAsync(ct);
        var typeNames = await db.PropertyTypes.AsNoTracking()
            .ToDictionaryAsync(t => t.Id, t => ar ? t.NameAr : t.NameEn, ct);
        var topTypes = typeCounts.Select(x => new CountByNameDto(typeNames.GetValueOrDefault(x.Id, "?"), x.Count)).ToList();

        var allStatuses = Enum.GetValues<ListingStatus>().ToDictionary(s => s, s => byStatus.GetValueOrDefault(s));
        var daily = await GetDailyAsync(since, days, ct);

        return new AdminStatsDto(allStatuses, newListings, newUsers, totalUsers,
            allStatuses[ListingStatus.PendingReview], openReports, pendingAgencies, topGovernorates, topTypes,
            await rates.GetUsdToSypRateAsync(ct), days, daily);
    }

    /// <summary>One point per day (zeros included, so the chart has no gaps).</summary>
    private async Task<IReadOnlyList<DailyCountDto>> GetDailyAsync(DateTime since, int days, CancellationToken ct)
    {
        var from = since.Date;
        var listings = await db.Listings.AsNoTracking()
            .Where(x => x.CreatedAt >= from)
            .GroupBy(x => x.CreatedAt.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Day, x => x.Count, ct);
        var users = await db.Users.AsNoTracking()
            .Where(u => u.CreatedAt >= from && !u.IsDeleted)
            .GroupBy(u => u.CreatedAt.Date)
            .Select(g => new { Day = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Day, x => x.Count, ct);

        return Enumerable.Range(0, days + 1)
            .Select(i => from.AddDays(i))
            .Select(d => new DailyCountDto(DateOnly.FromDateTime(d), listings.GetValueOrDefault(d), users.GetValueOrDefault(d)))
            .ToList();
    }
}
