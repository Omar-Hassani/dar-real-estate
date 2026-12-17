using System.Threading.RateLimiting;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;

namespace RealEstate.Application.Features.Chat;

/// <summary>
/// Per-user send limits, shared by the hub and the REST fallback (enforced inside the chat service, so neither path can bypass it).
/// In memory per API instance: with several instances behind a load balancer the effective limit is per instance.
/// </summary>
public interface IChatThrottle
{
    /// <summary>Consumes one send permit or throws <see cref="TooManyRequestsException"/>.</summary>
    void EnsureCanSend(Guid userId);
}

internal sealed class ChatThrottle : IChatThrottle, IDisposable
{
    private readonly PartitionedRateLimiter<Guid> _burst;
    private readonly PartitionedRateLimiter<Guid> _hourly;

    public ChatThrottle(IOptions<ChatOptions> options)
    {
        var o = options.Value;
        _burst = PartitionedRateLimiter.Create<Guid, Guid>(userId => RateLimitPartition.GetSlidingWindowLimiter(userId,
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = o.BurstLimit,
                Window = TimeSpan.FromSeconds(o.BurstWindowSeconds),
                SegmentsPerWindow = 5,
                QueueLimit = 0
            }));
        _hourly = PartitionedRateLimiter.Create<Guid, Guid>(userId => RateLimitPartition.GetFixedWindowLimiter(userId,
            _ => new FixedWindowRateLimiterOptions { PermitLimit = o.HourlyLimit, Window = TimeSpan.FromHours(1), QueueLimit = 0 }));
    }

    public void EnsureCanSend(Guid userId)
    {
        using var burst = _burst.AttemptAcquire(userId);
        if (!burst.IsAcquired) throw new TooManyRequestsException("Chat.TooFast");

        using var hourly = _hourly.AttemptAcquire(userId);
        if (!hourly.IsAcquired) throw new TooManyRequestsException("Chat.HourlyLimit");
    }

    public void Dispose()
    {
        _burst.Dispose();
        _hourly.Dispose();
    }
}
