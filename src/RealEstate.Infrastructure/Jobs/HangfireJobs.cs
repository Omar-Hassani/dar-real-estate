using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Jobs;
using RealEstate.Application.Features.Alerts;
using RealEstate.Application.Features.Notifications;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.ExchangeRates;
using RealEstate.Infrastructure.Persistence;

namespace RealEstate.Infrastructure.Jobs;

/// <summary>Section "Jobs": the Hangfire server.</summary>
public sealed class JobOptions
{
    public const string SectionName = "Jobs";

    /// <summary>False = no Hangfire (tests / tooling): event jobs run in process, recurring jobs don't run.</summary>
    public bool Enabled { get; set; } = true;
    [Range(1, 100)] public int WorkerCount { get; set; } = Math.Min(Environment.ProcessorCount * 2, 10);
    [Required] public string Schema { get; set; } = "hangfire";
}

/// <summary>Queue names, highest priority first (a worker always takes from the first non-empty queue).</summary>
public static class JobQueues
{
    public const string Critical = "critical";          // chat notifications
    public const string Notifications = "notifications";
    public const string Alerts = "alerts";              // saved-search / price-drop matching
    public const string Default = "default";            // recurring jobs
    public static readonly string[] All = [Critical, Notifications, Alerts, Default];
}

// =====================================================================================
// Job classes (resolved from DI by Hangfire for each execution: one scope per job)
// =====================================================================================

/// <summary>Notification delivery. 5 retries with growing delays; the attempts are also recorded in NotificationDeliveries.</summary>
public sealed class NotificationJobs(INotificationDeliveryService delivery)
{
    [DisplayName("Notification: plan {0}")]
    [AutomaticRetry(Attempts = 5, DelaysInSeconds = [10, 30, 90, 270, 810])]
    public Task PlanAsync(Guid notificationId, DeliveryOptions options, CancellationToken ct) =>
        delivery.PlanAsync(notificationId, options, ct);

    [DisplayName("Notification: {1} for {0}")]
    [AutomaticRetry(Attempts = 5, DelaysInSeconds = [10, 30, 90, 270, 810])]
    public Task DeliverAsync(Guid notificationId, NotificationChannel channel, DeliveryOptions options, CancellationToken ct) =>
        delivery.DeliverAsync(notificationId, channel, options, ct);
}

/// <summary>Event-triggered alerts.</summary>
public sealed class AlertJobs(ISavedSearchAlertService savedSearches, IPriceDropAlertService priceDrops)
{
    [DisplayName("Saved-search match for listing {0}")]
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [30, 120, 600])]
    public Task SavedSearchMatchAsync(Guid listingId, CancellationToken ct) => savedSearches.MatchNewListingAsync(listingId, ct);

    [DisplayName("Price drop for listing {0}")]
    [AutomaticRetry(Attempts = 3, DelaysInSeconds = [30, 120, 600])]
    public Task PriceDropAsync(Guid listingId, decimal previousPriceUsd, CancellationToken ct) =>
        priceDrops.NotifyFavoritesAsync(listingId, previousPriceUsd, ct);
}

/// <summary>
/// Recurring jobs. No automatic retry (the next run catches up) and no overlap (a slow run is not started twice).
/// </summary>
[AutomaticRetry(Attempts = 0, LogEvents = true)]
public sealed class RecurringJobs(
    IListingLifecycleService lifecycle,
    ISavedSearchAlertService savedSearches,
    IWeeklyDigestService weeklyDigest,
    IExchangeRateSynchronizer exchangeRates,
    ApplicationDbContext db,
    TimeProvider clock,
    ILogger<RecurringJobs> logger)
{
    private const int NoOverlapSeconds = 30 * 60;

    [DisplayName("Expire listings")]
    [DisableConcurrentExecution(NoOverlapSeconds)]
    public Task ExpireListingsAsync(CancellationToken ct) => lifecycle.ExpireListingsAsync(ct);

    [DisplayName("Clear expired featured")]
    [DisableConcurrentExecution(NoOverlapSeconds)]
    public Task ClearFeaturedAsync(CancellationToken ct) => lifecycle.ClearExpiredFeaturedAsync(ct);

    [DisplayName("Expiry reminders")]
    [DisableConcurrentExecution(NoOverlapSeconds)]
    public Task ExpiryRemindersAsync(CancellationToken ct) => lifecycle.SendExpiryRemindersAsync(ct);

    [DisplayName("Saved-search digest ({0})")]
    [DisableConcurrentExecution(NoOverlapSeconds)]
    public Task SavedSearchDigestAsync(NotificationFrequency frequency, CancellationToken ct) => savedSearches.SendDigestsAsync(frequency, ct);

    [DisplayName("Weekly email digest")]
    [DisableConcurrentExecution(2 * NoOverlapSeconds)]
    public Task WeeklyDigestAsync(CancellationToken ct) => weeklyDigest.SendAsync(ct);

    [DisplayName("Exchange-rate sync")]
    [DisableConcurrentExecution(5 * 60)]
    public Task ExchangeRateSyncAsync(CancellationToken ct) => exchangeRates.SyncOnceAsync(ct);

    /// <summary>Tokens / OTPs, old notifications (their delivery rows cascade).</summary>
    [DisplayName("Maintenance cleanup")]
    [DisableConcurrentExecution(NoOverlapSeconds)]
    public async Task CleanupAsync(CancellationToken ct)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var otps = await db.OtpCodes.Where(o => o.ExpiresAt < now.AddDays(-1)).ExecuteDeleteAsync(ct);
        var tokens = await db.RefreshTokens.Where(t => t.ExpiresAt < now.AddDays(-7)).ExecuteDeleteAsync(ct);

        var readBefore = now.AddDays(-90);
        var deletedBefore = now.AddDays(-30);
        var notifications = await db.Notifications.IgnoreQueryFilters()
            .Where(n => (n.IsRead && n.CreatedAt < readBefore) || (n.IsDeleted && n.DeletedAt < deletedBefore))
            .ExecuteDeleteAsync(ct);

        logger.LogInformation("Cleanup: {Otps} OTP codes, {Tokens} refresh tokens, {Notifications} old notifications deleted",
            otps, tokens, notifications);
    }
}

// =====================================================================================
// Ports over Hangfire
// =====================================================================================

internal sealed class HangfireNotificationJobScheduler(IBackgroundJobClient jobs) : INotificationJobScheduler
{
    public void EnqueuePlan(Guid notificationId, DeliveryOptions options) =>
        jobs.Enqueue<NotificationJobs>(Queue(options), j => j.PlanAsync(notificationId, options, CancellationToken.None));

    public void EnqueueDelivery(Guid notificationId, NotificationChannel channel, DeliveryOptions options, DateTime? notBefore)
    {
        if (notBefore is { } at && at > DateTime.UtcNow)
            jobs.Schedule<NotificationJobs>(Queue(options), j => j.DeliverAsync(notificationId, channel, options, CancellationToken.None),
                new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Utc)));
        else
            jobs.Enqueue<NotificationJobs>(Queue(options), j => j.DeliverAsync(notificationId, channel, options, CancellationToken.None));
    }

    private static string Queue(DeliveryOptions options) => options.Critical ? JobQueues.Critical : JobQueues.Notifications;
}

internal sealed class HangfireBackgroundJobQueue(IBackgroundJobClient jobs) : IBackgroundJobQueue
{
    public void ListingPublished(Guid listingId) =>
        jobs.Enqueue<AlertJobs>(JobQueues.Alerts, j => j.SavedSearchMatchAsync(listingId, CancellationToken.None));

    public void ListingPriceDropped(Guid listingId, decimal previousPriceUsd) =>
        jobs.Enqueue<AlertJobs>(JobQueues.Alerts, j => j.PriceDropAsync(listingId, previousPriceUsd, CancellationToken.None));
}

// =====================================================================================
// Schedules
// =====================================================================================

/// <summary>
/// Cron expressions for Syrian local times, written in UTC. Syria is on permanent UTC+3 (no DST since 2022), so the
/// conversion is exact all year and does not depend on the server's (possibly outdated) time-zone database.
/// </summary>
public static class SyriaCron
{
    private const int UtcOffsetHours = 3;

    public static string Daily(int hour, int minute = 0)
    {
        var (utcHour, _) = ToUtc(hour);
        return $"{minute} {utcHour} * * *";
    }

    public static string Weekly(DayOfWeek day, int hour, int minute = 0)
    {
        var (utcHour, dayShift) = ToUtc(hour);
        var utcDay = ((int)day + dayShift + 7) % 7;
        return $"{minute} {utcHour} * * {utcDay}";
    }

    private static (int Hour, int DayShift) ToUtc(int localHour)
    {
        var utc = localHour - UtcOffsetHours;
        return utc < 0 ? (utc + 24, -1) : (utc, 0);
    }
}

public static class RecurringJobSchedule
{
    public const string ExpireListings = "listings-expire";
    public const string ClearFeatured = "listings-featured-cleanup";
    public const string ExpiryReminders = "listings-expiry-reminders";
    public const string DailyDigest = "saved-search-digest-daily";
    public const string WeeklySearchDigest = "saved-search-digest-weekly";
    public const string WeeklyEmailDigest = "weekly-email-digest";
    public const string Cleanup = "maintenance-cleanup";
    public const string ExchangeRates = "exchange-rates-sync";

    /// <summary>Creates or updates every recurring job (idempotent; runs at each startup).</summary>
    public static void Register(IRecurringJobManager manager, ExchangeRateOptions exchangeRates)
    {
        var utc = new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc };

        manager.AddOrUpdate<RecurringJobs>(ExpireListings, JobQueues.Default, j => j.ExpireListingsAsync(CancellationToken.None), "5 * * * *", utc);
        manager.AddOrUpdate<RecurringJobs>(ClearFeatured, JobQueues.Default, j => j.ClearFeaturedAsync(CancellationToken.None), "10 * * * *", utc);
        manager.AddOrUpdate<RecurringJobs>(ExpiryReminders, JobQueues.Default, j => j.ExpiryRemindersAsync(CancellationToken.None), SyriaCron.Daily(9), utc);
        manager.AddOrUpdate<RecurringJobs>(DailyDigest, JobQueues.Default,
            j => j.SavedSearchDigestAsync(NotificationFrequency.Daily, CancellationToken.None), SyriaCron.Daily(8), utc);
        manager.AddOrUpdate<RecurringJobs>(WeeklySearchDigest, JobQueues.Default,
            j => j.SavedSearchDigestAsync(NotificationFrequency.Weekly, CancellationToken.None), SyriaCron.Weekly(DayOfWeek.Friday, 10), utc);
        manager.AddOrUpdate<RecurringJobs>(WeeklyEmailDigest, JobQueues.Default, j => j.WeeklyDigestAsync(CancellationToken.None),
            SyriaCron.Weekly(DayOfWeek.Friday, 11), utc);
        manager.AddOrUpdate<RecurringJobs>(Cleanup, JobQueues.Default, j => j.CleanupAsync(CancellationToken.None), SyriaCron.Daily(3), utc);

        if (exchangeRates.AutoSyncEnabled)
            manager.AddOrUpdate<RecurringJobs>(ExchangeRates, JobQueues.Default, j => j.ExchangeRateSyncAsync(CancellationToken.None),
                IntervalCron(exchangeRates.SyncIntervalMinutes), utc);
        else
            manager.RemoveIfExists(ExchangeRates);
    }

    /// <summary>Every N minutes when N divides an hour, every N hours when N is whole hours; otherwise every 30 minutes.</summary>
    public static string IntervalCron(int minutes) => minutes switch
    {
        <= 0 => "*/30 * * * *",
        < 60 when 60 % minutes == 0 => $"*/{minutes} * * * *",
        _ when minutes % 60 == 0 && 24 % (minutes / 60) == 0 => minutes == 60 ? "0 * * * *" : $"0 */{minutes / 60} * * *",
        _ => "*/30 * * * *"
    };
}
