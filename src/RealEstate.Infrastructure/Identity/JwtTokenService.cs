using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Options;

namespace RealEstate.Infrastructure.Identity;

public sealed class JwtTokenService(IOptions<JwtOptions> options, TimeProvider clock) : IJwtTokenService
{
    /// <summary>Different audience => a verification token can never be used as an access token.</summary>
    private const string VerificationAudience = "otp-verification";
    private const string PhoneClaim = "phone";
    private const string PurposeClaim = "purpose";

    private readonly JwtOptions _o = options.Value;
    private readonly JwtSecurityTokenHandler _handler = new() { MapInboundClaims = false };

    public static SymmetricSecurityKey CreateKey(string signingKey) => new(Encoding.UTF8.GetBytes(signingKey));

    public AccessTokenResult CreateAccessToken(ApplicationUser user, IEnumerable<string> roles)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var expires = now.AddMinutes(_o.AccessTokenMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
            new(AppClaims.Name, user.FullName),
            new(AppClaims.PhoneVerified, user.PhoneNumberConfirmed ? "true" : "false"),
            new(AppClaims.AccountType, user.AccountType.ToString()),
            new(AppClaims.Language, user.PreferredLanguage == Language.English ? "en" : "ar")
        };
        if (user.AgencyId is { } agencyId) claims.Add(new Claim(AppClaims.AgencyId, agencyId.ToString()));
        claims.AddRange(roles.Select(r => new Claim(AppClaims.Role, r)));

        var token = new JwtSecurityToken(_o.Issuer, _o.Audience, claims, now, expires, Credentials());
        return new AccessTokenResult(_handler.WriteToken(token), expires);
    }

    public string CreateVerificationToken(string phoneNumber, OtpPurpose purpose)
    {
        var now = clock.GetUtcNow().UtcDateTime;
        var token = new JwtSecurityToken(_o.Issuer, VerificationAudience,
            [new Claim(PhoneClaim, phoneNumber), new Claim(PurposeClaim, purpose.ToString())],
            now, now.AddMinutes(_o.VerificationTokenMinutes), Credentials());
        return _handler.WriteToken(token);
    }

    public string? ValidateVerificationToken(string token, OtpPurpose purpose)
    {
        try
        {
            var principal = _handler.ValidateToken(token, new TokenValidationParameters
            {
                ValidIssuer = _o.Issuer,
                ValidAudience = VerificationAudience,
                IssuerSigningKey = CreateKey(_o.SigningKey),
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                LifetimeValidator = (notBefore, expires, _, _) =>
                {
                    var now = clock.GetUtcNow().UtcDateTime;
                    return (notBefore is null || notBefore <= now.AddSeconds(30)) && expires > now.AddSeconds(-30);
                }
            }, out _);

            return principal.FindFirstValue(PurposeClaim) == purpose.ToString() ? principal.FindFirstValue(PhoneClaim) : null;
        }
        catch (Exception ex) when (ex is SecurityTokenException or ArgumentException)
        {
            return null;
        }
    }

    private SigningCredentials Credentials() => new(CreateKey(_o.SigningKey), SecurityAlgorithms.HmacSha256);
}
