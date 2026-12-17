using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using RealEstate.Application.Common.Caching;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.ExchangeRates;

public sealed record RateDto(decimal Buy, decimal Sell, decimal Mid, DateTime UpdatedAt, string? Source, bool IsManual);

/// <summary>Parallel = السوق الموازية (used for all conversions). Official = مصرف سورية المركزي (display only).</summary>
public sealed record CurrentRatesDto(string Pair, RateDto? Parallel, RateDto? Official);

public sealed record RatePointDto(DateTime Date, decimal Mid, ExchangeRateType Type);

public interface IExchangeRateQueryService
{
    Task<CurrentRatesDto> GetCurrentAsync(CancellationToken ct);
    Task<IReadOnlyList<RatePointDto>> GetHistoryAsync(int days, CancellationToken ct);
}

public sealed class ExchangeRateQueryService(
    IApplicationDbContext db,
    IExchangeRateService rates,
    HybridCache cache,
    TimeProvider clock) : IExchangeRateQueryService
{
    private static readonly string[] Tags = [CacheKeys.RatesTag];

    public async Task<CurrentRatesDto> GetCurrentAsync(CancellationToken ct) =>
        await cache.GetOrCreateAsync(CacheKeys.CurrentRates, async token =>
        {
            var (parallel, official) = await rates.GetCurrentAsync(token);
            return new CurrentRatesDto("USD/SYP", ToDto(parallel), ToDto(official));
        }, new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(5), LocalCacheExpiration = TimeSpan.FromMinutes(5) }, Tags, ct);

    /// <summary>One point per day (last value of the day) per rate type.</summary>
    public async Task<IReadOnlyList<RatePointDto>> GetHistoryAsync(int days, CancellationToken ct)
    {
        days = Math.Clamp(days, 1, 365);
        return await cache.GetOrCreateAsync(CacheKeys.RateHistory(days), async token =>
        {
            var since = clock.GetUtcNow().UtcDateTime.Date.AddDays(-days);
            var rows = await db.ExchangeRates.AsNoTracking()
                .Where(r => r.Currency.Code == "SYP" && r.EffectiveFrom >= since)
                .OrderBy(r => r.EffectiveFrom)
                .Select(r => new { r.EffectiveFrom, r.MidRate, r.RateType })
                .ToListAsync(token);

            return (IReadOnlyList<RatePointDto>)rows
                .GroupBy(r => (r.EffectiveFrom.Date, r.RateType))
                .Select(g => new RatePointDto(g.Key.Date, g.Last().MidRate, g.Key.RateType))
                .OrderBy(p => p.Date).ThenBy(p => p.Type)
                .ToList();
        }, new HybridCacheEntryOptions { Expiration = TimeSpan.FromMinutes(30), LocalCacheExpiration = TimeSpan.FromMinutes(30) }, Tags, ct);
    }

    private static RateDto? ToDto(RateSnapshot? s) =>
        s is null ? null : new RateDto(s.Buy, s.Sell, s.Mid, s.EffectiveFrom, s.Source, s.IsManual);
}
