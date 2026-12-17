using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using RealEstate.Application;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Options;
using RealEstate.Infrastructure.Persistence;

namespace RealEstate.Infrastructure.Identity;

/// <summary>
/// One-time codes: cryptographically random, stored as HMAC (keyed by the JWT secret), single use,
/// expiry + per-phone cooldown + hourly cap + attempt limit.
/// </summary>
public sealed class OtpService(
    ApplicationDbContext db,
    ISmsSender sms,
    ICurrentUserService currentUser,
    IStringLocalizer<SharedResource> l,
    IOptions<OtpOptions> otpOptions,
    IOptions<JwtOptions> jwtOptions,
    TimeProvider clock) : IOtpService
{
    private readonly OtpOptions _o = otpOptions.Value;
    private DateTime Now => clock.GetUtcNow().UtcDateTime;

    public async Task<OtpSendResult> SendAsync(string phoneNumber, OtpPurpose purpose, OtpChannel channel, CancellationToken ct)
    {
        var hourAgo = Now.AddHours(-1);
        var recent = await db.OtpCodes.AsNoTracking()
            .Where(o => o.PhoneNumber == phoneNumber && o.CreatedAt >= hourAgo)
            .OrderByDescending(o => o.CreatedAt)
            .Select(o => o.CreatedAt)
            .ToListAsync(ct);

        if (recent.Count >= _o.MaxPerPhonePerHour) throw new TooManyRequestsException("Auth.OtpHourlyLimit");

        if (recent.Count > 0)
        {
            var wait = _o.ResendCooldownSeconds - (int)(Now - recent[0]).TotalSeconds;
            if (wait > 0) throw new TooManyRequestsException("Auth.OtpCooldown", wait);
        }

        // Invalidate previous unused codes for the same purpose: only the latest code works.
        var previous = await db.OtpCodes
            .Where(o => o.PhoneNumber == phoneNumber && o.Purpose == purpose && o.ConsumedAt == null && o.ExpiresAt > Now)
            .ToListAsync(ct);
        foreach (var p in previous) p.ConsumedAt = Now;

        var code = GenerateCode(_o.CodeLength);
        var userId = await db.Users.Where(u => u.PhoneNumber == phoneNumber && !u.IsDeleted).Select(u => (Guid?)u.Id).FirstOrDefaultAsync(ct);

        db.OtpCodes.Add(new OtpCode
        {
            PhoneNumber = phoneNumber,
            UserId = userId,
            CodeHash = Hash(phoneNumber, code),
            Purpose = purpose,
            Channel = channel,
            CreatedAt = Now,
            ExpiresAt = Now.AddMinutes(_o.ExpiryMinutes),
            IpAddress = currentUser.IpAddress
        });
        await db.SaveChangesAsync(ct);

        await sms.SendAsync(phoneNumber, l["Auth.OtpMessage", code, _o.ExpiryMinutes], channel, ct);
        return new OtpSendResult(_o.ExpiryMinutes * 60, _o.ResendCooldownSeconds);
    }

    public async Task<bool> VerifyAsync(string phoneNumber, string code, OtpPurpose purpose, CancellationToken ct)
    {
        var otp = await db.OtpCodes
            .Where(o => o.PhoneNumber == phoneNumber && o.Purpose == purpose && o.ConsumedAt == null && o.ExpiresAt > Now)
            .OrderByDescending(o => o.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (otp is null) return false;

        if (otp.AttemptCount >= _o.MaxAttempts)
            throw new TooManyRequestsException("Auth.OtpTooManyAttempts");

        var expected = Convert.FromHexString(otp.CodeHash);
        var actual = Convert.FromHexString(Hash(phoneNumber, code.Trim()));
        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            otp.AttemptCount++;
            await db.SaveChangesAsync(ct);
            if (otp.AttemptCount >= _o.MaxAttempts) throw new TooManyRequestsException("Auth.OtpTooManyAttempts");
            return false;
        }

        otp.ConsumedAt = Now;
        await db.SaveChangesAsync(ct);
        return true;
    }

    internal static string GenerateCode(int length)
    {
        var max = (int)Math.Pow(10, length);
        return RandomNumberGenerator.GetInt32(0, max).ToString(new string('0', length));
    }

    /// <summary>HMAC binds the code to the phone number, so a leaked hash table is useless without the server secret.</summary>
    private string Hash(string phone, string code)
    {
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(jwtOptions.Value.SigningKey));
        return Convert.ToHexString(hmac.ComputeHash(Encoding.UTF8.GetBytes($"{phone}:{code}")));
    }
}
