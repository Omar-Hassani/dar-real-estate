using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.ExchangeRates;
using RealEstate.Infrastructure.Persistence;

namespace RealEstate.Infrastructure.BackgroundJobs;

/// <summary>Base for periodic jobs: runs once at startup, then every <see cref="Interval"/>; errors are logged, never crash the host.</summary>
public abstract class PeriodicJob(IServiceScopeFactory scopeFactory, ILogger logger) : BackgroundService
{
    protected abstract TimeSpan Interval { get; }
    protected virtual TimeSpan InitialDelay => TimeSpan.FromSeconds(10);
    protected virtual bool Enabled => true;

    protected abstract Task RunAsync(IServiceProvider services, CancellationToken ct);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!Enabled) return;
        try { await Task.Delay(InitialDelay, stoppingToken); } catch (OperationCanceledException) { return; }

        using var timer = new PeriodicTimer(Interval);
        do
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await RunAsync(scope.ServiceProvider, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                logger.LogError(ex, "Background job {Job} failed", GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

/// <summary>
/// Counts views in memory (one per viewer per hour) and flushes them to the DB every minute in a single
/// UPDATE per listing — avoids a write on the hot Listings row for every page view.
/// </summary>
public sealed class BufferedViewCounter(IMemoryCache cache) : IViewCounter
{
    private ConcurrentDictionary<Guid, int> _pending = new();

    public void RegisterView(Guid listingId, string viewerKey)
    {
        var dedupeKey = $"view:{listingId:N}:{viewerKey}";
        if (cache.TryGetValue(dedupeKey, out _)) return;
        cache.Set(dedupeKey, true, TimeSpan.FromHours(1));
        _pending.AddOrUpdate(listingId, 1, (_, count) => count + 1);
    }

    /// <summary>Atomically takes the pending counts.</summary>
    public IReadOnlyDictionary<Guid, int> Drain() => Interlocked.Exchange(ref _pending, new ConcurrentDictionary<Guid, int>());

    public void Restore(IReadOnlyDictionary<Guid, int> counts)
    {
        foreach (var (id, count) in counts) _pending.AddOrUpdate(id, count, (_, c) => c + count);
    }
}

public sealed class ViewCountFlushJob(IServiceScopeFactory scopes, BufferedViewCounter counter, ILogger<ViewCountFlushJob> logger)
    : PeriodicJob(scopes, logger)
{
    protected override TimeSpan Interval => TimeSpan.FromMinutes(1);

    protected override async Task RunAsync(IServiceProvider services, CancellationToken ct)
    {
        var counts = counter.Drain();
        if (counts.Count == 0) return;

        var db = services.GetRequiredService<ApplicationDbContext>();
        try
        {
            foreach (var group in counts.GroupBy(c => c.Value))
            {
                var ids = group.Select(g => g.Key).ToList();
                var increment = group.Key;
                await db.Listings.IgnoreQueryFilters().Where(x => ids.Contains(x.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(x => x.ViewCount, x => x.ViewCount + increment), ct);
            }
        }
        catch
        {
            counter.Restore(counts); // retry on next tick
            throw;
        }
    }
}

