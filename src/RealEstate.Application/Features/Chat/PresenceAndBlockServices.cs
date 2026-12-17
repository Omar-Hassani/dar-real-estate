using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Realtime;
using RealEstate.Domain.Entities.Interaction;

namespace RealEstate.Application.Features.Chat;

/// <summary>Online status: tracks live connections and announces online / offline to watchers.</summary>
public interface IPresenceService
{
    Task UserConnectedAsync(Guid userId, string connectionId, CancellationToken ct);
    Task UserDisconnectedAsync(Guid userId, string connectionId, CancellationToken ct);
    Task<PresenceDto> GetAsync(Guid userId, CancellationToken ct);
}

public sealed class PresenceService(
    IApplicationDbContext db,
    IPresenceTracker tracker,
    IRealtimeNotifier notifier,
    TimeProvider clock,
    ILogger<PresenceService> logger) : IPresenceService
{
    public async Task UserConnectedAsync(Guid userId, string connectionId, CancellationToken ct)
    {
        if (!await tracker.ConnectedAsync(userId, connectionId)) return;
        if (!await ShowsStatusAsync(userId, ct)) return;
        await notifier.PresenceChangedAsync(new PresenceDto(userId, true, null, false), ct);
    }

    public async Task UserDisconnectedAsync(Guid userId, string connectionId, CancellationToken ct)
    {
        if (!await tracker.DisconnectedAsync(userId, connectionId)) return;

        var now = clock.GetUtcNow().UtcDateTime;
        try
        {
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.LastSeenAt, now), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not store LastSeenAt for {UserId}", userId);
        }

        if (await ShowsStatusAsync(userId, ct))
            await notifier.PresenceChangedAsync(new PresenceDto(userId, false, now, false), ct);
    }

    public async Task<PresenceDto> GetAsync(Guid userId, CancellationToken ct)
    {
        var user = await db.Users.AsNoTracking().Where(u => u.Id == userId)
                       .Select(u => new { u.ShowOnlineStatus, u.LastSeenAt })
                       .FirstOrDefaultAsync(ct)
                   ?? throw new NotFoundException("Entity.User", userId);
        if (!user.ShowOnlineStatus) return new PresenceDto(userId, false, null, true);
        return new PresenceDto(userId, await tracker.IsOnlineAsync(userId), user.LastSeenAt, false);
    }

    private Task<bool> ShowsStatusAsync(Guid userId, CancellationToken ct) =>
        db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.ShowOnlineStatus).FirstOrDefaultAsync(ct);
}

/// <summary>Blocking between two users: no messages either way, in any conversation.</summary>
public interface IUserBlockService
{
    Task BlockAsync(Guid userId, Guid targetUserId, CancellationToken ct);
    Task UnblockAsync(Guid userId, Guid targetUserId, CancellationToken ct);
    Task<IReadOnlyList<BlockedUserDto>> GetBlockedAsync(Guid userId, CancellationToken ct);
}

public sealed class UserBlockService(IApplicationDbContext db, TimeProvider clock) : IUserBlockService
{
    public async Task BlockAsync(Guid userId, Guid targetUserId, CancellationToken ct)
    {
        if (userId == targetUserId) throw new BusinessRuleException("Chat.CannotBlockSelf");
        if (!await db.Users.AnyAsync(u => u.Id == targetUserId && !u.IsDeleted, ct)) throw new NotFoundException("Entity.User", targetUserId);
        if (await db.UserBlocks.AnyAsync(b => b.BlockerId == userId && b.BlockedId == targetUserId, ct)) return; // idempotent

        db.UserBlocks.Add(new UserBlock { BlockerId = userId, BlockedId = targetUserId, CreatedAt = clock.GetUtcNow().UtcDateTime });
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Blocked twice at the same moment: fine if the row is there, otherwise a real failure.
            if (!await db.UserBlocks.AsNoTracking().AnyAsync(b => b.BlockerId == userId && b.BlockedId == targetUserId, ct)) throw;
        }
    }

    public Task UnblockAsync(Guid userId, Guid targetUserId, CancellationToken ct) =>
        db.UserBlocks.Where(b => b.BlockerId == userId && b.BlockedId == targetUserId).ExecuteDeleteAsync(ct);

    public async Task<IReadOnlyList<BlockedUserDto>> GetBlockedAsync(Guid userId, CancellationToken ct) =>
        await db.UserBlocks.AsNoTracking()
            .Where(b => b.BlockerId == userId)
            .OrderByDescending(b => b.CreatedAt)
            .Select(b => new BlockedUserDto(b.BlockedId, b.Blocked.FullName, b.Blocked.ProfileImageUrl, b.CreatedAt))
            .ToListAsync(ct);
}
