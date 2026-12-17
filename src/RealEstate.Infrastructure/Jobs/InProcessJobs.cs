using System.Threading.Channels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using RealEstate.Application.Common.Jobs;
using RealEstate.Application.Features.Alerts;
using RealEstate.Application.Features.Notifications;
using RealEstate.Domain.Enums;

namespace RealEstate.Infrastructure.Jobs;

/// <summary>
/// Fallback runner when Hangfire is disabled (Jobs:Enabled = false — tests, tooling): two workers, optional delay,
/// retries with backoff 10 s → 30 s → 90 s → 4.5 min. Jobs are in memory only and lost on restart, which is why
/// production uses Hangfire.
/// </summary>
internal sealed class InProcessJobRunner(TimeProvider clock)
{
    internal sealed record Job(string Name, Func<IServiceProvider, CancellationToken, Task> Work, int MaxAttempts, int Attempt = 1);

    private readonly Channel<Job> _queue = Channel.CreateUnbounded<Job>();

    internal ChannelReader<Job> Reader => _queue.Reader;

    public void Enqueue(string name, Func<IServiceProvider, CancellationToken, Task> work, DateTime? notBefore = null, int maxAttempts = 5) =>
        Write(new Job(name, work, maxAttempts), notBefore);

    internal void Retry(Job job) =>
        Write(job with { Attempt = job.Attempt + 1 },
            clock.GetUtcNow().UtcDateTime + TimeSpan.FromSeconds(10 * Math.Pow(3, job.Attempt - 1)));

    private void Write(Job job, DateTime? notBefore)
    {
        var wait = notBefore is { } at ? at - clock.GetUtcNow().UtcDateTime : TimeSpan.Zero;
        if (wait <= TimeSpan.Zero)
        {
            _queue.Writer.TryWrite(job);
            return;
        }
        _ = Task.Delay(wait).ContinueWith(_ => _queue.Writer.TryWrite(job), TaskScheduler.Default);
    }
}

internal sealed class InProcessJobWorker(InProcessJobRunner runner, IServiceScopeFactory scopes, ILogger<InProcessJobWorker> logger)
    : BackgroundService
{
    private const int Workers = 2;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => RunAsync(stoppingToken)));

    private async Task RunAsync(CancellationToken ct)
    {
        await foreach (var job in runner.Reader.ReadAllAsync(ct))
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                await job.Work(scope.ServiceProvider, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                if (job.Attempt < job.MaxAttempts)
                {
                    logger.LogWarning(ex, "Job {Job} failed (attempt {Attempt}); retrying", job.Name, job.Attempt);
                    runner.Retry(job);
                }
                else
                {
                    logger.LogError(ex, "Job {Job} gave up after {Attempts} attempts", job.Name, job.Attempt);
                }
            }
        }
    }
}

internal sealed class InProcessNotificationJobScheduler(InProcessJobRunner runner) : INotificationJobScheduler
{
    public void EnqueuePlan(Guid notificationId, DeliveryOptions options) =>
        runner.Enqueue($"notification-plan:{notificationId}",
            (sp, ct) => sp.GetRequiredService<INotificationDeliveryService>().PlanAsync(notificationId, options, ct));

    public void EnqueueDelivery(Guid notificationId, NotificationChannel channel, DeliveryOptions options, DateTime? notBefore) =>
        runner.Enqueue($"notification-{channel}:{notificationId}",
            (sp, ct) => sp.GetRequiredService<INotificationDeliveryService>().DeliverAsync(notificationId, channel, options, ct),
            notBefore);
}

internal sealed class InProcessBackgroundJobQueue(InProcessJobRunner runner) : IBackgroundJobQueue
{
    public void ListingPublished(Guid listingId) =>
        runner.Enqueue($"saved-search-match:{listingId}",
            (sp, ct) => sp.GetRequiredService<ISavedSearchAlertService>().MatchNewListingAsync(listingId, ct), maxAttempts: 3);

    public void ListingPriceDropped(Guid listingId, decimal previousPriceUsd) =>
        runner.Enqueue($"price-drop:{listingId}",
            (sp, ct) => sp.GetRequiredService<IPriceDropAlertService>().NotifyFavoritesAsync(listingId, previousPriceUsd, ct), maxAttempts: 3);
}
