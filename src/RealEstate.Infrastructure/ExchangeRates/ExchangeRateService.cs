using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Persistence;

namespace RealEstate.Infrastructure.ExchangeRates;

/// <summary>Conversion with the latest parallel-market rate (cached 5 minutes in memory).</summary>
public sealed class ExchangeRateService(ApplicationDbContext db, IMemoryCache cache) : IExchangeRateService
{
    private const string CacheKey = "fx:usd-syp:parallel";
    public const string UsdCode = "USD";
    public const string SypCode = "SYP";

    public async Task<decimal?> GetUsdToSypRateAsync(CancellationToken ct = default)
    {
        if (cache.TryGetValue(CacheKey, out decimal cached)) return cached;

        var rate = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.Currency.Code == SypCode && r.RateType == ExchangeRateType.ParallelMarket)
            .OrderByDescending(r => r.EffectiveFrom)
            .Select(r => (decimal?)r.MidRate)
            .FirstOrDefaultAsync(ct);

        if (rate is not null) cache.Set(CacheKey, rate.Value, TimeSpan.FromMinutes(5));
        return rate;
    }

    public async Task<decimal> ToUsdAsync(decimal amount, int currencyId, CancellationToken ct = default)
    {
        var code = await db.Currencies.AsNoTracking().Where(c => c.Id == currencyId).Select(c => c.Code).FirstAsync(ct);
        return await ToUsdAsync(amount, code, ct)
               ?? throw new InvalidOperationException("No USD/SYP rate available yet — sync has not run or admin must enter one.");
    }

    public async Task<decimal?> ToUsdAsync(decimal? amount, string currencyCode, CancellationToken ct = default)
    {
        if (amount is null) return null;
        if (currencyCode == UsdCode) return amount;
        if (currencyCode != SypCode) throw new NotSupportedException($"No exchange rate source for {currencyCode}.");

        var rate = await GetUsdToSypRateAsync(ct);
        return rate is null ? null : Math.Round(amount.Value / rate.Value, 2, MidpointRounding.AwayFromZero);
    }

    public async Task<(RateSnapshot? Parallel, RateSnapshot? Official)> GetCurrentAsync(CancellationToken ct = default)
    {
        var latest = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.Currency.Code == SypCode)
            .GroupBy(r => r.RateType)
            .Select(g => g.OrderByDescending(r => r.EffectiveFrom).First())
            .ToListAsync(ct);

        RateSnapshot? Snap(ExchangeRateType type) => latest.Where(r => r.RateType == type)
            .Select(r => new RateSnapshot(r.BuyRate, r.SellRate, r.MidRate, r.EffectiveFrom, r.ProviderName, r.Source == ExchangeRateSource.Manual))
            .FirstOrDefault();

        return (Snap(ExchangeRateType.ParallelMarket), Snap(ExchangeRateType.Official));
    }

    public void InvalidateCache() => cache.Remove(CacheKey);
}
