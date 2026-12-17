using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Caching;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Features.Admin;
using RealEstate.Domain.Entities.Finance;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Persistence;

namespace RealEstate.Infrastructure.ExchangeRates;

/// <summary>
/// Polls the providers (primary -> fallback), validates the value, stores it, and triggers the
/// PriceInUsd recalculation of SYP listings when the rate moved enough.
/// </summary>
public sealed class ExchangeRateSynchronizer(
    ApplicationDbContext db,
    IEnumerable<IExchangeRateProvider> providers,
    IExchangeRateService rateService,
    IListingPriceRecalculator recalculator,
    HybridCache cache,
    IOptions<ExchangeRateOptions> options,
    TimeProvider clock,
    ILogger<ExchangeRateSynchronizer> logger) : IExchangeRateSynchronizer
{
    private readonly ExchangeRateOptions _o = options.Value;

    public async Task<bool> SyncOnceAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var syp = await db.Currencies.AsNoTracking().FirstAsync(c => c.Code == ExchangeRateService.SypCode, ct);

        var last = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.CurrencyId == syp.Id && r.RateType == ExchangeRateType.ParallelMarket)
            .OrderByDescending(r => r.EffectiveFrom)
            .FirstOrDefaultAsync(ct);

        if (last?.LockedUntil > now)
        {
            logger.LogInformation("Manual rate {Rate} is locked until {Until}; skipping sync", last.MidRate, last.LockedUntil);
            return false;
        }

        var quote = await FetchValidatedQuoteAsync(providers.ToList(), last?.MidRate, ct);
        if (quote is null) return false;

        var changePct = last is null ? 100m : Math.Abs(quote.MarketMid - last.MidRate) / last.MidRate * 100m;
        var stale = last is null || now - last.CreatedAt > TimeSpan.FromHours(_o.ForceStoreAfterHours);
        if (changePct < _o.MinChangePercentToStore && !stale)
        {
            logger.LogDebug("Rate {Mid} unchanged ({Change:F2}%), not stored", quote.MarketMid, changePct);
            return false;
        }

        // Unique index (CurrencyId, RateType, EffectiveFrom): providers may repeat the same observation time.
        var effectiveFrom = last is not null && quote.ObservedAtUtc <= last.EffectiveFrom ? now : quote.ObservedAtUtc;

        db.ExchangeRates.Add(new ExchangeRate
        {
            CurrencyId = syp.Id,
            RateType = ExchangeRateType.ParallelMarket,
            BuyRate = quote.MarketBuy,
            SellRate = quote.MarketSell,
            MidRate = quote.MarketMid,
            EffectiveFrom = effectiveFrom,
            Source = ExchangeRateSource.Api,
            ProviderName = quote.Provider
        });

        if (quote is { OfficialBuy: > 0, OfficialSell: > 0 })
            await AddOfficialIfChangedAsync(syp.Id, quote, effectiveFrom, ct);

        await db.SaveChangesAsync(ct);
        rateService.InvalidateCache();
        await cache.RemoveByTagAsync(CacheKeys.RatesTag, ct);
        logger.LogInformation("USD/SYP parallel rate stored: {Buy}/{Sell} (mid {Mid}) from {Provider}, change {Change:F2}%",
            quote.MarketBuy, quote.MarketSell, quote.MarketMid, quote.Provider, changePct);

        if (last is null || changePct >= _o.RecalculateListingsThresholdPercent)
            await recalculator.RecalculateSypListingsAsync(quote.MarketMid, ct);

        return true;
    }

    private async Task<UsdRateQuote?> FetchValidatedQuoteAsync(IReadOnlyList<IExchangeRateProvider> all, decimal? lastMid, CancellationToken ct)
    {
        UsdRateQuote? suspicious = null;

        foreach (var provider in all)
        {
            var q = await provider.GetUsdRateAsync(ct);
            if (q is null) continue;

            if (q.MarketMid < _o.MinValidRate || q.MarketMid > _o.MaxValidRate || q.MarketSell < q.MarketBuy)
            {
                logger.LogWarning("{Provider} returned an invalid rate {Buy}/{Sell}", q.Provider, q.MarketBuy, q.MarketSell);
                continue;
            }

            // A big jump must be confirmed by a second provider.
            if (suspicious is not null)
            {
                var diff = Math.Abs(q.MarketMid - suspicious.MarketMid) / suspicious.MarketMid * 100m;
                if (diff <= _o.ConfirmationTolerancePercent) return suspicious;
                logger.LogWarning("Providers disagree: {P1}={M1}, {P2}={M2}", suspicious.Provider, suspicious.MarketMid, q.Provider, q.MarketMid);
                continue;
            }

            if (lastMid is not null)
            {
                var jump = Math.Abs(q.MarketMid - lastMid.Value) / lastMid.Value * 100m;
                if (jump > _o.MaxDeviationPercent)
                {
                    logger.LogWarning("{Provider} rate {Mid} jumped {Jump:F1}% vs {Last}; waiting for confirmation", q.Provider, q.MarketMid, jump, lastMid);
                    suspicious = q;
                    continue;
                }
            }

            return q;
        }

        if (suspicious is not null)
            logger.LogError("Unconfirmed rate jump to {Mid} rejected — admin should verify and enter the rate manually", suspicious.MarketMid);
        else
            logger.LogError("No exchange-rate provider returned a usable value");
        return null;
    }

    private async Task AddOfficialIfChangedAsync(int sypId, UsdRateQuote q, DateTime effectiveFrom, CancellationToken ct)
    {
        var mid = Math.Round((q.OfficialBuy!.Value + q.OfficialSell!.Value) / 2m, 4);
        var lastOfficial = await db.ExchangeRates.AsNoTracking()
            .Where(r => r.CurrencyId == sypId && r.RateType == ExchangeRateType.Official)
            .OrderByDescending(r => r.EffectiveFrom)
            .Select(r => (decimal?)r.MidRate)
            .FirstOrDefaultAsync(ct);
        if (lastOfficial == mid) return;

        db.ExchangeRates.Add(new ExchangeRate
        {
            CurrencyId = sypId,
            RateType = ExchangeRateType.Official,
            BuyRate = q.OfficialBuy.Value,
            SellRate = q.OfficialSell.Value,
            MidRate = mid,
            EffectiveFrom = effectiveFrom,
            Source = ExchangeRateSource.Api,
            ProviderName = q.Provider
        });
    }
}

/// <summary>
/// Set-based UPDATE in ReferenceNumber ranges (short transactions, no long table lock).
/// Bypasses the change tracker / audit interceptor on purpose: this is not a user edit.
/// </summary>
public sealed class ListingPriceRecalculator(
    ApplicationDbContext db,
    IOptions<ExchangeRateOptions> options,
    ILogger<ListingPriceRecalculator> logger) : IListingPriceRecalculator
{
    public async Task<int> RecalculateSypListingsAsync(decimal usdToSypMid, CancellationToken ct)
    {
        var sypId = await db.Currencies.Where(c => c.Code == ExchangeRateService.SypCode).Select(c => c.Id).FirstAsync(ct);
        var range = await db.Listings.IgnoreQueryFilters()
            .Where(l => l.CurrencyId == sypId)
            .GroupBy(_ => 1)
            .Select(g => new { Min = g.Min(l => l.ReferenceNumber), Max = g.Max(l => l.ReferenceNumber) })
            .FirstOrDefaultAsync(ct);
        if (range is null) return 0;

        var batch = options.Value.RecalculateBatchSize;
        var total = 0;
        for (var from = range.Min; from <= range.Max; from += batch)
        {
            var to = from + batch;
            total += await db.Listings.IgnoreQueryFilters()
                .Where(l => l.CurrencyId == sypId && l.ReferenceNumber >= from && l.ReferenceNumber < to)
                .ExecuteUpdateAsync(s => s.SetProperty(l => l.PriceInUsd, l => Math.Round(l.Price / usdToSypMid, 2)), ct);
        }

        logger.LogInformation("Recalculated PriceInUsd for {Count} SYP listings at rate {Mid}", total, usdToSypMid);
        return total;
    }
}
