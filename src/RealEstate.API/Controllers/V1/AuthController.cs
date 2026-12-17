using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using RealEstate.API.Contracts;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Features.Auth;
using static RealEstate.API.Extensions.ServiceCollectionExtensions;

namespace RealEstate.API.Controllers.V1;

/// <summary>
/// Phone + OTP registration/login (primary), email/phone + password (secondary), JWT with refresh-token rotation.
/// Web clients receive the refresh token in an HttpOnly cookie; mobile clients send "X-Client-Type: mobile" to get it in the body.
/// </summary>
[Route("api/v{version:apiVersion}/auth")]
public sealed class AuthController(IAuthService auth, IConfiguration configuration) : ApiControllerBase
{
    private const string MobileClientHeader = "X-Client-Type";
    private string CookieName => configuration["Auth:RefreshCookieName"] ?? "refresh_token";

    /// <summary>Send a one-time code (SMS / WhatsApp). Cooldown 60s, max 5/hour per phone.</summary>
    [HttpPost("otp/send")]
    [AllowAnonymous, EnableRateLimiting(RateLimits.Otp)]
    [ProducesResponseType(typeof(ApiResponse<OtpSentResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<ApiResponse<OtpSentResponse>>> SendOtp(SendOtpRequest request, CancellationToken ct) =>
        Success(await auth.SendOtpAsync(request, ct), "Auth.OtpSent");

    /// <summary>Verify the code. Login → tokens. Registration / PasswordReset → verificationToken (15 min).</summary>
    [HttpPost("otp/verify")]
    [AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    [ProducesResponseType(typeof(ApiResponse<OtpVerifiedResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<ApiResponse<OtpVerifiedResponse>>> VerifyOtp(VerifyOtpRequest request, CancellationToken ct)
    {
        var result = await auth.VerifyOtpAsync(request, ct);
        return Success(result.Auth is null ? result : result with { Auth = WithRefreshCookie(result.Auth) });
    }

    /// <summary>Create the account with a verified phone (verificationToken from otp/verify).</summary>
    [HttpPost("register")]
    [AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApiResponse<AuthResponse>>> Register(RegisterRequest request, CancellationToken ct) =>
        Success(WithRefreshCookie(await auth.RegisterAsync(request, ct)), "Auth.Registered");

    /// <summary>Login with email or phone + password. Locked for 15 min after 5 failures.</summary>
    [HttpPost("login")]
    [AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<AuthResponse>>> Login(PasswordLoginRequest request, CancellationToken ct) =>
        Success(WithRefreshCookie(await auth.LoginWithPasswordAsync(request, ct)));

    /// <summary>Rotate the refresh token (cookie or body) and get a new access token.</summary>
    [HttpPost("refresh")]
    // Own, looser limit: every page load / new tab refreshes, and many users share one carrier IP (CGNAT).
    // Refresh tokens are 64 random bytes, so this limit is abuse protection only, not brute-force defence.
    [AllowAnonymous, EnableRateLimiting(RateLimits.Refresh)]
    [ProducesResponseType(typeof(ApiResponse<AuthResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiResponse<object>), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<ApiResponse<AuthResponse>>> Refresh(RefreshTokenRequest? request, CancellationToken ct)
    {
        var token = request?.RefreshToken ?? Request.Cookies[CookieName]
                    ?? throw new UnauthorizedException("Auth.InvalidRefreshToken");
        return Success(WithRefreshCookie(await auth.RefreshAsync(token, ct)));
    }

    /// <summary>Revoke the current session (or all devices).</summary>
    [HttpPost("logout")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<object>>> Logout(LogoutRequest? request, CancellationToken ct)
    {
        await auth.LogoutAsync(request?.RefreshToken ?? Request.Cookies[CookieName], request?.AllDevices ?? false, ct);
        Response.Cookies.Delete(CookieName, CookieOptions(DateTimeOffset.UnixEpoch));
        return Success("Auth.LoggedOut");
    }

    /// <summary>Start password reset: OTP to the phone or a code to the email (same response either way).</summary>
    [HttpPost("password/forgot")]
    [AllowAnonymous, EnableRateLimiting(RateLimits.Otp)]
    public async Task<ActionResult<ApiResponse<object>>> ForgotPassword(ForgotPasswordRequest request, CancellationToken ct)
    {
        await auth.ForgotPasswordAsync(request, ct);
        return Success("Auth.PasswordResetSent");
    }

    /// <summary>Set a new password (verificationToken from otp/verify, or email + code). Signs out all devices.</summary>
    [HttpPost("password/reset")]
    [AllowAnonymous, EnableRateLimiting(RateLimits.Auth)]
    public async Task<ActionResult<ApiResponse<object>>> ResetPassword(ResetPasswordRequest request, CancellationToken ct)
    {
        await auth.ResetPasswordAsync(request, ct);
        return Success("Auth.PasswordResetDone");
    }

    /// <summary>Change (or set the first) password of the signed-in user.</summary>
    [HttpPost("password/change")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<object>>> ChangePassword(ChangePasswordRequest request, CancellationToken ct)
    {
        await auth.ChangePasswordAsync(request, ct);
        return Success("Auth.PasswordChanged");
    }

    /// <summary>Current user (roles, verification) — used by Angular after a page reload.</summary>
    [HttpGet("me")]
    [Authorize]
    public async Task<ActionResult<ApiResponse<CurrentUserDto>>> Me(CancellationToken ct) =>
        Success(await auth.GetCurrentUserAsync(ct));

    /// <summary>Web: refresh token goes to an HttpOnly cookie and is removed from the body. Mobile: kept in the body.</summary>
    private AuthResponse WithRefreshCookie(AuthResponse response)
    {
        if (string.Equals(Request.Headers[MobileClientHeader], "mobile", StringComparison.OrdinalIgnoreCase) || response.RefreshToken is null)
            return response;

        Response.Cookies.Append(CookieName, response.RefreshToken, CookieOptions(response.RefreshTokenExpiresAt));
        return response with { RefreshToken = null };
    }

    private CookieOptions CookieOptions(DateTimeOffset expires) => new()
    {
        HttpOnly = true,
        Secure = true,
        SameSite = Enum.TryParse<SameSiteMode>(configuration["Auth:RefreshCookieSameSite"], out var mode) ? mode : SameSiteMode.Strict,
        Path = "/api",
        Expires = expires,
        IsEssential = true
    };
}
