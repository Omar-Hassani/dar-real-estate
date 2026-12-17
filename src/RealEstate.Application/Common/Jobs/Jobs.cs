using System.ComponentModel.DataAnnotations;

namespace RealEstate.Application.Common.Jobs;

/// <summary>
/// Event-triggered background work. Callers enqueue AFTER their SaveChangesAsync, so a job never sees uncommitted data;
/// each job reloads what it needs and is a no-op if the state changed meanwhile. Hangfire-backed in production.
/// </summary>
public interface IBackgroundJobQueue
{
    /// <summary>A listing became visible: notify "instant" saved searches that match it.</summary>
    void ListingPublished(Guid listingId);

    /// <summary>The owner lowered the price: notify users who favorited it. <paramref name="previousPriceUsd"/> = price before the edit.</summary>
    void ListingPriceDropped(Guid listingId, decimal previousPriceUsd);
}

/// <summary>Section "Alerts": thresholds of the alert jobs.</summary>
public sealed class AlertOptions
{
    public const string SectionName = "Alerts";

    /// <summary>Minimum price decrease (percent, in USD) that triggers a "price dropped" notification.</summary>
    [Range(0.1, 90)] public decimal PriceDropMinPercent { get; set; } = 2;
    /// <summary>The expiry reminder is sent this many days before a listing expires.</summary>
    [Range(1, 30)] public int ExpiryReminderDays { get; set; } = 3;
    /// <summary>Safety cap of saved searches checked for one new listing (after the indexed pre-filter).</summary>
    [Range(100, 100_000)] public int MaxInstantMatchCandidates { get; set; } = 5000;
    /// <summary>Users per batch in the weekly digest.</summary>
    [Range(10, 5000)] public int DigestBatchSize { get; set; } = 200;
}
