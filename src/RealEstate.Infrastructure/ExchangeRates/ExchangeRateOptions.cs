namespace RealEstate.Infrastructure.ExchangeRates;

public sealed class ExchangeRateOptions
{
    public const string SectionName = "ExchangeRates";

    public bool AutoSyncEnabled { get; set; } = true;
    /// <summary>How often the APIs are polled. The market moves several times a day.</summary>
    public int SyncIntervalMinutes { get; set; } = 30;

    /// <summary>A new row is stored only if the mid rate moved at least this much (avoids thousands of identical rows)...</summary>
    public decimal MinChangePercentToStore { get; set; } = 0.1m;
    /// <summary>...or if the last stored row is older than this (proves the sync is alive).</summary>
    public int ForceStoreAfterHours { get; set; } = 6;

    /// <summary>
    /// Safety net: a jump bigger than this vs. the last stored rate is accepted only if a SECOND provider confirms it
    /// (within ConfirmationTolerancePercent). Protects prices from a broken/typo API value.
    /// </summary>
    public decimal MaxDeviationPercent { get; set; } = 8m;
    public decimal ConfirmationTolerancePercent { get; set; } = 2m;

    /// <summary>Hard bounds for a NEW-pound USD rate. Anything outside is rejected.</summary>
    public decimal MinValidRate { get; set; } = 50m;
    public decimal MaxValidRate { get; set; } = 1000m;

    /// <summary>Listings priced in SYP get PriceInUsd recalculated when the mid rate moved at least this much.</summary>
    public decimal RecalculateListingsThresholdPercent { get; set; } = 0.5m;
    public int RecalculateBatchSize { get; set; } = 5000;

    public string LiraScopeBaseUrl { get; set; } = "https://lirascope.syria-cloud.sy/";
    public string BankSyriaBaseUrl { get; set; } = "https://banksyria.com/";
    public int HttpTimeoutSeconds { get; set; } = 15;
}
