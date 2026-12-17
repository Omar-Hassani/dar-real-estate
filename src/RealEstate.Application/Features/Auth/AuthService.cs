using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Security;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Enums;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Features.Auth;

public interface IAuthService
{
    Task<OtpSentResponse> SendOtpAsync(SendOtpRequest request, CancellationToken ct);
    Task<OtpVerifiedResponse> VerifyOtpAsync(VerifyOtpRequest request, CancellationToken ct);
    Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct);
    Task<AuthResponse> LoginWithPasswordAsync(PasswordLoginRequest request, CancellationToken ct);
    Task<AuthResponse> RefreshAsync(string refreshToken, CancellationToken ct);
    Task LogoutAsync(string? refreshToken, bool allDevices, CancellationToken ct);
    Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct);
    Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct);
    Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct);
    Task<CurrentUserDto> GetCurrentUserAsync(CancellationToken ct);
}

public sealed class AuthService(
    UserManager<ApplicationUser> userManager,
    IApplicationDbContext db,
    IOtpService otp,
    IJwtTokenService jwt,
    IRefreshTokenService refreshTokens,
    ICurrentUserService currentUser,
    IEmailSender email,
    IStringLocalizer<SharedResource> l,
    TimeProvider clock,
    ILogger<AuthService> logger) : IAuthService
{
    private const string ResetPurpose = "ResetPassword";

    public async Task<OtpSentResponse> SendOtpAsync(SendOtpRequest request, CancellationToken ct)
    {
        var phone = PhoneNumber.Parse(request.PhoneNumber).Value;
        var user = await FindByPhoneAsync(phone, ct);

        if (request.Purpose == OtpPurpose.Registration && user is not null)
            throw new ConflictException("Auth.PhoneAlreadyRegistered");

        // Login / reset for an unknown number: answer exactly like a success (no account enumeration).
        if (request.Purpose != OtpPurpose.Registration && user is null)
        {
            logger.LogInformation("OTP {Purpose} requested for unknown phone {Phone}", request.Purpose, Mask(phone));
            return new OtpSentResponse(300, 60);
        }

        var result = await otp.SendAsync(phone, request.Purpose, request.Channel, ct);
        return new OtpSentResponse(result.ExpiresInSeconds, result.ResendAfterSeconds);
    }

    public async Task<OtpVerifiedResponse> VerifyOtpAsync(VerifyOtpRequest request, CancellationToken ct)
    {
        var phone = PhoneNumber.Parse(request.PhoneNumber).Value;
        if (!await otp.VerifyAsync(phone, request.Code, request.Purpose, ct))
            throw new BusinessRuleException("Auth.InvalidOtp");

        var user = await FindByPhoneAsync(phone, ct);

        if (request.Purpose == OtpPurpose.Login)
        {
            if (user is null) throw new BusinessRuleException("Auth.InvalidOtp");
            await EnsureCanSignInAsync(user);
            if (!user.PhoneNumberConfirmed)
            {
                user.PhoneNumberConfirmed = true;
                await userManager.UpdateAsync(user);
            }
            return new OtpVerifiedResponse(null, true, await CreateAuthResponseAsync(user, ct));
        }

        return new OtpVerifiedResponse(jwt.CreateVerificationToken(phone, request.Purpose), user is not null, null);
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken ct)
    {
        var phone = jwt.ValidateVerificationToken(request.VerificationToken, OtpPurpose.Registration)
                    ?? throw new BusinessRuleException("Auth.InvalidVerificationToken");

        if (await FindByPhoneAsync(phone, ct) is not null)
            throw new ConflictException("Auth.PhoneAlreadyRegistered");

        var normalizedEmail = string.IsNullOrWhiteSpace(request.Email) ? null : request.Email.Trim();
        if (normalizedEmail is not null && await userManager.FindByEmailAsync(normalizedEmail) is { IsDeleted: false })
            throw new ConflictException("Auth.EmailAlreadyRegistered");

        var user = new ApplicationUser
        {
            UserName = phone,
            PhoneNumber = phone,
            PhoneNumberConfirmed = true,
            Email = normalizedEmail,
            FullName = request.FullName.Trim(),
            PreferredLanguage = request.PreferredLanguage,
            CountryOfResidence = request.CountryOfResidence?.ToUpperInvariant(),
            AccountType = AccountType.Individual
        };

        var created = string.IsNullOrEmpty(request.Password)
            ? await userManager.CreateAsync(user)
            : await userManager.CreateAsync(user, request.Password);
        ThrowIfFailed(created);
        ThrowIfFailed(await userManager.AddToRoleAsync(user, Roles.User));

        logger.LogInformation("User {UserId} registered", user.Id);
        return await CreateAuthResponseAsync(user, ct);
    }

    public async Task<AuthResponse> LoginWithPasswordAsync(PasswordLoginRequest request, CancellationToken ct)
    {
        var identifier = request.Identifier.Trim();
        var user = identifier.Contains('@')
            ? await userManager.FindByEmailAsync(identifier)
            : PhoneNumber.Normalize(identifier) is { } phone ? await FindByPhoneAsync(phone, ct) : null;

        if (user is null || user.IsDeleted || !await userManager.HasPasswordAsync(user))
            throw new UnauthorizedException("Auth.InvalidCredentials");

        if (await userManager.IsLockedOutAsync(user))
            throw new ForbiddenException("Auth.AccountLocked");

        if (!await userManager.CheckPasswordAsync(user, request.Password))
        {
            await userManager.AccessFailedAsync(user); // locks after MaxFailedAccessAttempts
            throw new UnauthorizedException("Auth.InvalidCredentials");
        }

        await userManager.ResetAccessFailedCountAsync(user);
        return await CreateAuthResponseAsync(user, ct);
    }

    public async Task<AuthResponse> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        var (userId, token) = await refreshTokens.RotateAsync(refreshToken, ct);
        var user = await userManager.FindByIdAsync(userId.ToString())
                   ?? throw new UnauthorizedException("Auth.InvalidRefreshToken");

        await EnsureCanSignInAsync(user);
        var roles = await userManager.GetRolesAsync(user);
        var access = jwt.CreateAccessToken(user, roles);
        return new AuthResponse(access.Token, access.ExpiresAt, token.Token, token.ExpiresAt, ToDto(user, roles));
    }

    public async Task LogoutAsync(string? refreshToken, bool allDevices, CancellationToken ct)
    {
        if (allDevices && currentUser.UserId is { } userId)
            await refreshTokens.RevokeAllAsync(userId, ct);
        else if (!string.IsNullOrEmpty(refreshToken))
            await refreshTokens.RevokeAsync(refreshToken, ct);
    }

    public async Task ForgotPasswordAsync(ForgotPasswordRequest request, CancellationToken ct)
    {
        if (!string.IsNullOrEmpty(request.PhoneNumber))
        {
            await SendOtpAsync(new SendOtpRequest(request.PhoneNumber, OtpPurpose.PasswordReset), ct);
            return;
        }

        var user = await userManager.FindByEmailAsync(request.Email!.Trim());
        if (user is null || user.IsDeleted) return; // no enumeration

        // 6-digit TOTP code from the Identity email token provider.
        var code = await userManager.GenerateUserTokenAsync(user, TokenOptions.DefaultEmailProvider, ResetPurpose);
        await email.SendAsync(user.Email!, l["Auth.ResetEmailSubject"], $"<p>{l["Auth.ResetEmailBody", code]}</p>", ct);
    }

    public async Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct)
    {
        ApplicationUser? user;
        if (!string.IsNullOrEmpty(request.VerificationToken))
        {
            var phone = jwt.ValidateVerificationToken(request.VerificationToken, OtpPurpose.PasswordReset)
                        ?? throw new BusinessRuleException("Auth.PasswordResetFailed");
            user = await FindByPhoneAsync(phone, ct);
        }
        else
        {
            user = await userManager.FindByEmailAsync(request.Email!.Trim());
            if (user is not null &&
                !await userManager.VerifyUserTokenAsync(user, TokenOptions.DefaultEmailProvider, ResetPurpose, request.Code!))
                user = null;
        }

        if (user is null || user.IsDeleted) throw new BusinessRuleException("Auth.PasswordResetFailed");

        var resetToken = await userManager.GeneratePasswordResetTokenAsync(user);
        ThrowIfFailed(await userManager.ResetPasswordAsync(user, resetToken, request.NewPassword));
        await userManager.ResetAccessFailedCountAsync(user);
        await refreshTokens.RevokeAllAsync(user.Id, ct); // sign out everywhere
    }

    public async Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct)
    {
        var user = await GetCurrentUserEntityAsync();

        IdentityResult result;
        if (await userManager.HasPasswordAsync(user))
        {
            if (string.IsNullOrEmpty(request.CurrentPassword) ||
                !await userManager.CheckPasswordAsync(user, request.CurrentPassword))
                throw new BusinessRuleException("Auth.WrongCurrentPassword");
            result = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        }
        else
        {
            result = await userManager.AddPasswordAsync(user, request.NewPassword); // OTP-only account sets a first password
        }

        ThrowIfFailed(result);
    }

    public async Task<CurrentUserDto> GetCurrentUserAsync(CancellationToken ct)
    {
        var user = await GetCurrentUserEntityAsync();
        return ToDto(user, await userManager.GetRolesAsync(user));
    }

    // ---------- helpers ----------

    private async Task<AuthResponse> CreateAuthResponseAsync(ApplicationUser user, CancellationToken ct)
    {
        user.LastLoginAt = clock.GetUtcNow().UtcDateTime;
        await userManager.UpdateAsync(user);

        var roles = await userManager.GetRolesAsync(user);
        var access = jwt.CreateAccessToken(user, roles);
        var refresh = await refreshTokens.IssueAsync(user.Id, ct);
        return new AuthResponse(access.Token, access.ExpiresAt, refresh.Token, refresh.ExpiresAt, ToDto(user, roles));
    }

    private async Task EnsureCanSignInAsync(ApplicationUser user)
    {
        if (user.IsDeleted) throw new ForbiddenException("Auth.AccountDisabled");
        if (await userManager.IsLockedOutAsync(user)) throw new ForbiddenException("Auth.AccountLocked");
    }

    private async Task<ApplicationUser> GetCurrentUserEntityAsync()
    {
        var id = currentUser.UserId ?? throw new UnauthorizedException();
        var user = await userManager.FindByIdAsync(id.ToString());
        return user is null || user.IsDeleted ? throw new UnauthorizedException() : user;
    }

    private Task<ApplicationUser?> FindByPhoneAsync(string phone, CancellationToken ct) =>
        db.Users.FirstOrDefaultAsync(u => u.PhoneNumber == phone && !u.IsDeleted, ct);

    internal static CurrentUserDto ToDto(ApplicationUser u, IEnumerable<string> roles) => new(
        u.Id, u.FullName, u.PhoneNumber, u.Email, u.ProfileImageUrl, roles.ToList(), u.AccountType,
        u.PhoneNumberConfirmed, u.PreferredLanguage, u.AgencyId);

    private void ThrowIfFailed(IdentityResult result)
    {
        if (result.Succeeded) return;

        // Identity error descriptions are English-only => map the common ones to localized messages.
        var failures = result.Errors.Select(e => e.Code switch
        {
            var c when c.StartsWith("Password", StringComparison.Ordinal) => new ValidationFailure("password", l["Validation.PasswordPolicy"]),
            "DuplicateEmail" => new ValidationFailure("email", l["Auth.EmailAlreadyRegistered"]),
            "DuplicateUserName" => new ValidationFailure("phoneNumber", l["Auth.PhoneAlreadyRegistered"]),
            "InvalidToken" => new ValidationFailure("token", l["Auth.PasswordResetFailed"]),
            _ => new ValidationFailure(string.Empty, e.Description)
        }).DistinctBy(f => f.Message).ToList();

        throw new ValidationException(failures);
    }

    private static string Mask(string phone) => phone.Length > 4 ? new string('*', phone.Length - 4) + phone[^4..] : "****";
}
