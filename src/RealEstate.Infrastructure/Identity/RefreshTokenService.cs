using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Realtime;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Infrastructure.Options;
using RealEstate.Infrastructure.Persistence;

namespace RealEstate.Infrastructure.Identity;

/// <summary>
/// Opaque refresh tokens (64 random bytes). Only the SHA-256 hash is stored.
/// Rotation: every refresh revokes the used token. Presenting an already-revoked token = theft => all sessions revoked.
/// </summary>
public sealed class RefreshTokenService(
    ApplicationDbContext db,
    ICurrentUserService currentUser,
    IOptions<JwtOptions> options,
    TimeProvider clock,
    IRealtimeNotifier realtime,
    ILogger<RefreshTokenService> logger) : IRefreshTokenService
{
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<RefreshTokenResult> IssueAsync(Guid userId, CancellationToken ct)
    {
        var (token, entity) = Create(userId);
        db.RefreshTokens.Add(entity);
        await db.SaveChangesAsync(ct);
        return token;
    }

    public async Task<(Guid UserId, RefreshTokenResult Token)> RotateAsync(string refreshToken, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var existing = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash, ct)
                       ?? throw new UnauthorizedException("Auth.InvalidRefreshToken");

        if (existing.RevokedAt is not null)
        {
            logger.LogWarning("Refresh token reuse detected for user {UserId}; revoking all sessions", existing.UserId);
            await RevokeAllAsync(existing.UserId, ct);
            throw new UnauthorizedException("Auth.InvalidRefreshToken");
        }
        if (existing.ExpiresAt <= Now) throw new UnauthorizedException("Auth.InvalidRefreshToken");

        var (token, replacement) = Create(existing.UserId);
        existing.RevokedAt = Now;
        existing.RevokedByIp = currentUser.IpAddress;
        existing.ReplacedByTokenHash = replacement.TokenHash;
        db.RefreshTokens.Add(replacement);
        await db.SaveChangesAsync(ct);

        return (existing.UserId, token);
    }

    public async Task RevokeAsync(string refreshToken, CancellationToken ct)
    {
        var hash = Hash(refreshToken);
        var token = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == hash && t.RevokedAt == null, ct);
        if (token is null) return;
        token.RevokedAt = Now;
        token.RevokedByIp = currentUser.IpAddress;
        await db.SaveChangesAsync(ct);
    }

    public async Task RevokeAllAsync(Guid userId, CancellationToken ct)
    {
        var now = Now;
        var ip = currentUser.IpAddress;
        await db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now).SetProperty(t => t.RevokedByIp, ip), ct);

        // Open tabs / devices learn it at once (ban, sign out everywhere, password reset) instead of at the next refresh.
        await realtime.SessionRevokedAsync(userId, ct);
    }

    private (RefreshTokenResult Token, RefreshToken Entity) Create(Guid userId)
    {
        var raw = Base64UrlEncode(RandomNumberGenerator.GetBytes(64));
        var expires = Now.AddDays(options.Value.RefreshTokenDays);
        var entity = new RefreshToken
        {
            UserId = userId,
            TokenHash = Hash(raw),
            CreatedAt = Now,
            ExpiresAt = expires,
            CreatedByIp = currentUser.IpAddress,
            DeviceInfo = currentUser.UserAgent is { Length: > 256 } ua ? ua[..256] : currentUser.UserAgent
        };
        return (new RefreshTokenResult(raw, expires), entity);
    }

    internal static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
