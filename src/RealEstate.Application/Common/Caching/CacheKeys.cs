using RealEstate.Application.Common.Localization;

namespace RealEstate.Application.Common.Caching;

/// <summary>HybridCache keys (per language when the payload is localized) and invalidation tags.</summary>
public static class CacheKeys
{
    public const string LocationsTag = "locations";
    public const string LookupsTag = "lookups";
    public const string RatesTag = "rates";

    public static string Governorates => $"loc:gov:{Lang.Current}";
    public static string Cities(int governorateId) => $"loc:cities:{governorateId}:{Lang.Current}";
    public static string Neighborhoods(int cityId) => $"loc:nb:{cityId}:{Lang.Current}";
    public static string LookupsBundle => $"lookups:all:{Lang.Current}";
    public const string CurrentRates = "rates:current";
    public static string RateHistory(int days) => $"rates:history:{days}";
}
