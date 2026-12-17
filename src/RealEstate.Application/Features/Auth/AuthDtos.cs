using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Auth;

/// <summary>Send a one-time code to a phone number.</summary>
/// <param name="PhoneNumber">Syrian (0933123456) or international (+49...) number.</param>
/// <param name="Purpose">Registration, Login or PasswordReset.</param>
/// <param name="Channel">Sms (default) or WhatsApp.</param>
public sealed record SendOtpRequest(string PhoneNumber, OtpPurpose Purpose, OtpChannel Channel = OtpChannel.Sms);

public sealed record OtpSentResponse(int ExpiresInSeconds, int ResendAfterSeconds);

public sealed record VerifyOtpRequest(string PhoneNumber, string Code, OtpPurpose Purpose);

/// <summary>
/// Registration / PasswordReset: VerificationToken is returned (valid 15 minutes).
/// Login: Auth is returned directly.
/// </summary>
public sealed record OtpVerifiedResponse(string? VerificationToken, bool IsRegistered, AuthResponse? Auth);

public sealed record RegisterRequest(
    string VerificationToken,
    string FullName,
    string? Password,
    string? Email,
    Language PreferredLanguage = Language.Arabic,
    string? CountryOfResidence = null);

/// <param name="Identifier">Email or phone number.</param>
public sealed record PasswordLoginRequest(string Identifier, string Password);

/// <param name="RefreshToken">Optional in the body: web clients send it in the HttpOnly cookie.</param>
public sealed record RefreshTokenRequest(string? RefreshToken);

public sealed record LogoutRequest(string? RefreshToken, bool AllDevices = false);

/// <summary>Provide PhoneNumber (OTP is sent) or Email (a reset code is emailed).</summary>
public sealed record ForgotPasswordRequest(string? PhoneNumber, string? Email);

/// <summary>Phone flow: VerificationToken from /otp/verify (purpose PasswordReset). Email flow: Email + Code from the email.</summary>
public sealed record ResetPasswordRequest(string? VerificationToken, string? Email, string? Code, string NewPassword);

public sealed record ChangePasswordRequest(string? CurrentPassword, string NewPassword);

public sealed record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAt,
    string? RefreshToken,
    DateTime RefreshTokenExpiresAt,
    CurrentUserDto User);

public sealed record CurrentUserDto(
    Guid Id,
    string FullName,
    string? PhoneNumber,
    string? Email,
    string? AvatarUrl,
    IReadOnlyList<string> Roles,
    AccountType AccountType,
    bool IsPhoneVerified,
    Language PreferredLanguage,
    Guid? AgencyId);
