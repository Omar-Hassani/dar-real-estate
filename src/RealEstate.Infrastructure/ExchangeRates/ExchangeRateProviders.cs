using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace RealEstate.Infrastructure.ExchangeRates;

/// <summary>USD rates in NEW Syrian pounds. Official values are optional (not every provider has them).</summary>
public sealed record UsdRateQuote(
    decimal MarketBuy,
    decimal MarketSell,
    DateTime ObservedAtUtc,
    decimal? OfficialBuy,
    decimal? OfficialSell,
    string Provider)
{
    public decimal MarketMid => Math.Round((MarketBuy + MarketSell) / 2m, 4);
}

public interface IExchangeRateProvider
{
    string Name { get; }
    /// <summary>Returns null when the provider is down or the payload is unusable (never throws for expected failures).</summary>
    Task<UsdRateQuote?> GetUsdRateAsync(CancellationToken ct);
}

internal static class RateNormalizer
{
    // New pound trades ~100-200 per USD. A value above this threshold is an OLD-pound figure (×100).
    private const decimal OldPoundThreshold = 2_000m;

    public static decimal ToNewPound(decimal value, ILogger logger, string provider)
    {
        if (value <= OldPoundThreshold) return value;
        logger.LogWarning("{Provider} returned {Value}: looks like an OLD-pound value, dividing by 100", provider, value);
        return value / 100m;
    }

    public static decimal? GetDecimal(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDecimal() : null;

    public static string? GetString(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    public static DateTime? GetDate(JsonElement e, string name) =>
        e.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String && p.TryGetDateTime(out var d)
            ? d.ToUniversalTime() : null;
}

/// <summary>
/// LiraScope — https://lirascope.syria-cloud.sy/en/api-docs
/// GET /api/v1/rates/latest?currencies=USD  (public, no key, 60 req/min per IP).
/// Payload: { timestampUtc, cbsRates:[{currency,buy,sell,mid,timestampUtc}], marketRates:[...] }
/// </summary>
public sealed class LiraScopeRateProvider(HttpClient http, ILogger<LiraScopeRateProvider> logger) : IExchangeRateProvider
{
    public string Name => "LiraScope";

    public async Task<UsdRateQuote?> GetUsdRateAsync(CancellationToken ct)
    {
        try
        {
            using var doc = await http.GetFromJsonAsync<JsonDocument>("api/v1/rates/latest?currencies=USD&lang=en", ct);
            if (doc is null) return null;
            var root = doc.RootElement;

            var market = FindUsd(root, "marketRates");
            if (market is null) { logger.LogWarning("LiraScope: no USD in marketRates"); return null; }

            var buy = RateNormalizer.GetDecimal(market.Value, "buy");
            var sell = RateNormalizer.GetDecimal(market.Value, "sell");
            if (buy is null || sell is null) return null;

            var official = FindUsd(root, "cbsRates");
            decimal? oBuy = official is null ? null : RateNormalizer.GetDecimal(official.Value, "buy");
            decimal? oSell = official is null ? null : RateNormalizer.GetDecimal(official.Value, "sell");

            var observed = RateNormalizer.GetDate(market.Value, "timestampUtc")
                           ?? RateNormalizer.GetDate(root, "timestampUtc")
                           ?? DateTime.UtcNow;

            return new UsdRateQuote(
                RateNormalizer.ToNewPound(buy.Value, logger, Name),
                RateNormalizer.ToNewPound(sell.Value, logger, Name),
                observed,
                oBuy is null ? null : RateNormalizer.ToNewPound(oBuy.Value, logger, Name),
                oSell is null ? null : RateNormalizer.ToNewPound(oSell.Value, logger, Name),
                Name);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            logger.LogWarning(ex, "LiraScope request failed");
            return null;
        }
    }

    private static JsonElement? FindUsd(JsonElement root, string arrayName)
    {
        if (!root.TryGetProperty(arrayName, out var arr) || arr.ValueKind != JsonValueKind.Array) return null;
        foreach (var item in arr.EnumerateArray())
            if (string.Equals(RateNormalizer.GetString(item, "currency"), "USD", StringComparison.OrdinalIgnoreCase))
                return item;
        return null;
    }
}

/// <summary>
/// BankSyria open data — https://banksyria.com/api/rates (no key; terms/limits undocumented => fallback only).
/// Payload: { currencyNote, official:{value}, streetMedian, quotes:[{market:"street"|"official"|..., city, buy, sell, observedAt}] }
/// buy/sell are already normalised to the NEW pound (asPublished may be old pound — ignored).
/// </summary>
public sealed class BankSyriaRateProvider(HttpClient http, ILogger<BankSyriaRateProvider> logger) : IExchangeRateProvider
{
    public string Name => "BankSyria";

    public async Task<UsdRateQuote?> GetUsdRateAsync(CancellationToken ct)
    {
        try
        {
            using var doc = await http.GetFromJsonAsync<JsonDocument>("api/rates", ct);
            if (doc is null) return null;
            var root = doc.RootElement;

            // Street (parallel) quotes with both buy and sell. Prefer nationwide quotes over single-city ones.
            var street = new List<(decimal Buy, decimal Sell, DateTime At, bool General)>();
            decimal? oBuy = null, oSell = null;

            if (root.TryGetProperty("quotes", out var quotes) && quotes.ValueKind == JsonValueKind.Array)
            {
                foreach (var q in quotes.EnumerateArray())
                {
                    var market = RateNormalizer.GetString(q, "market");
                    var buy = RateNormalizer.GetDecimal(q, "buy");
                    var sell = RateNormalizer.GetDecimal(q, "sell");
                    if (market == "official") { oBuy = buy; oSell = sell; continue; }
                    if (market != "street" || buy is null || sell is null) continue;

                    var city = RateNormalizer.GetString(q, "city");
                    var general = city is null || city.Contains("general", StringComparison.OrdinalIgnoreCase);
                    var at = RateNormalizer.GetDate(q, "observedAt") ?? DateTime.UtcNow;
                    street.Add((buy.Value, sell.Value, at, general));
                }
            }

            if (street.Count > 0)
            {
                var pool = street.Any(s => s.General) ? street.Where(s => s.General).ToList() : street;
                var latest = pool.OrderByDescending(s => s.At).First();
                return new UsdRateQuote(
                    RateNormalizer.ToNewPound(latest.Buy, logger, Name),
                    RateNormalizer.ToNewPound(latest.Sell, logger, Name),
                    latest.At, oBuy, oSell, Name);
            }

            // Fallback: single median value.
            var median = RateNormalizer.GetDecimal(root, "streetMedian");
            if (median is null) { logger.LogWarning("BankSyria: no street quotes"); return null; }
            var m = RateNormalizer.ToNewPound(median.Value, logger, Name);
            return new UsdRateQuote(m, m, RateNormalizer.GetDate(root, "generatedAt") ?? DateTime.UtcNow, oBuy, oSell, Name);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException)
        {
            logger.LogWarning(ex, "BankSyria request failed");
            return null;
        }
    }
}
