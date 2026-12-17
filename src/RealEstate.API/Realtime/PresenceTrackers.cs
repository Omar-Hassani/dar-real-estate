using RealEstate.Application.Common.Realtime;
using StackExchange.Redis;

namespace RealEstate.API.Realtime;

/// <summary>Single-instance presence: connection ids per user in memory.</summary>
public sealed class InMemoryPresenceTracker : IPresenceTracker
{
    private readonly Dictionary<Guid, HashSet<string>> _connections = new();
    private readonly Lock _lock = new();

    public Task<bool> ConnectedAsync(Guid userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(userId, out var set)) _connections[userId] = set = [];
            set.Add(connectionId);
            return Task.FromResult(set.Count == 1);
        }
    }

    public Task<bool> DisconnectedAsync(Guid userId, string connectionId)
    {
        lock (_lock)
        {
            if (!_connections.TryGetValue(userId, out var set) || !set.Remove(connectionId)) return Task.FromResult(false);
            if (set.Count > 0) return Task.FromResult(false);
            _connections.Remove(userId);
            return Task.FromResult(true);
        }
    }

    public Task<bool> IsOnlineAsync(Guid userId)
    {
        lock (_lock) return Task.FromResult(_connections.ContainsKey(userId));
    }
}

/// <summary>
/// Multi-instance presence in Redis.
/// Each user has a set of "{instance}:{connectionId}". Each API instance keeps a heartbeat key alive (TTL 60 s, renewed
/// every 20 s); members of an instance whose heartbeat expired (crash, kill -9) are treated as gone and cleaned lazily.
/// </summary>
public sealed class RedisPresenceTracker(IConnectionMultiplexer redis, ILogger<RedisPresenceTracker> logger)
    : IPresenceTracker, IHostedService, IDisposable
{
    private const string Prefix = "dar:presence:";
    private static readonly TimeSpan HeartbeatTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan HeartbeatInterval = TimeSpan.FromSeconds(20);

    private readonly string _instanceId = Guid.NewGuid().ToString("N");
    private Timer? _timer;

    private IDatabase Db => redis.GetDatabase();
    private static RedisKey UserKey(Guid userId) => $"{Prefix}u:{userId:N}";
    private static RedisKey InstanceKey(string instanceId) => $"{Prefix}i:{instanceId}";

    public async Task<bool> ConnectedAsync(Guid userId, string connectionId)
    {
        await Db.SetAddAsync(UserKey(userId), $"{_instanceId}:{connectionId}");
        return await LiveCountAsync(userId) == 1;
    }

    public async Task<bool> DisconnectedAsync(Guid userId, string connectionId)
    {
        var removed = await Db.SetRemoveAsync(UserKey(userId), $"{_instanceId}:{connectionId}");
        return removed && await LiveCountAsync(userId) == 0;
    }

    public async Task<bool> IsOnlineAsync(Guid userId) => await LiveCountAsync(userId) > 0;

    /// <summary>Counts members whose instance is alive and removes the dead ones.</summary>
    private async Task<int> LiveCountAsync(Guid userId)
    {
        var db = Db;
        var members = await db.SetMembersAsync(UserKey(userId));
        if (members.Length == 0) return 0;

        var alive = new Dictionary<string, bool>();
        var dead = new List<RedisValue>();
        var count = 0;
        foreach (var member in members)
        {
            var text = member.ToString();
            var instance = text[..Math.Max(0, text.IndexOf(':'))];
            if (!alive.TryGetValue(instance, out var isAlive))
                alive[instance] = isAlive = instance == _instanceId || await db.KeyExistsAsync(InstanceKey(instance));
            if (isAlive) count++;
            else dead.Add(member);
        }
        if (dead.Count > 0) await db.SetRemoveAsync(UserKey(userId), dead.ToArray());
        return count;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await BeatAsync();
        _timer = new Timer(_ => _ = BeatAsync(), null, HeartbeatInterval, HeartbeatInterval);
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_timer is not null) await _timer.DisposeAsync();
        try
        {
            // Graceful shutdown: this instance's connections stop counting immediately.
            await Db.KeyDeleteAsync(InstanceKey(_instanceId));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not remove the presence heartbeat");
        }
    }

    private async Task BeatAsync()
    {
        try
        {
            await Db.StringSetAsync(InstanceKey(_instanceId), DateTime.UtcNow.Ticks, HeartbeatTtl);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Presence heartbeat to Redis failed");
        }
    }

    public void Dispose() => _timer?.Dispose();
}
