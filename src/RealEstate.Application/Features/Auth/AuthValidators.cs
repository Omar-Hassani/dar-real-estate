using FluentValidation;
using Microsoft.Extensions.Localization;
using RealEstate.Application.Common.Validation;
using RealEstate.Domain.Enums;

namespace RealEstate.Application.Features.Auth;

public sealed class SendOtpRequestValidator : AbstractValidator<SendOtpRequest>
{
    public SendOtpRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.PhoneNumber).NotEmpty().ValidPhone(l);
        RuleFor(x => x.Purpose).IsInEnum().NotEqual(OtpPurpose.PhoneChange);
        RuleFor(x => x.Channel).IsInEnum();
    }
}

public sealed class VerifyOtpRequestValidator : AbstractValidator<VerifyOtpRequest>
{
    public VerifyOtpRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.PhoneNumber).NotEmpty().ValidPhone(l);
        RuleFor(x => x.Code).NotEmpty().Length(4, 8).Matches("^[0-9]+$");
        RuleFor(x => x.Purpose).IsInEnum();
    }
}

public sealed class RegisterRequestValidator : AbstractValidator<RegisterRequest>
{
    public RegisterRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.VerificationToken).NotEmpty();
        RuleFor(x => x.FullName).NotEmpty().MinimumLength(3).MaximumLength(150);
        RuleFor(x => x.Password).StrongPassword(l).When(x => !string.IsNullOrEmpty(x.Password));
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrEmpty(x.Email));
        RuleFor(x => x.PreferredLanguage).IsInEnum();
        RuleFor(x => x.CountryOfResidence).Length(2).Matches("^[A-Za-z]{2}$").When(x => x.CountryOfResidence is not null);
    }
}

public sealed class PasswordLoginRequestValidator : AbstractValidator<PasswordLoginRequest>
{
    public PasswordLoginRequestValidator()
    {
        RuleFor(x => x.Identifier).NotEmpty().MaximumLength(256);
        RuleFor(x => x.Password).NotEmpty().MaximumLength(100);
    }
}

public sealed class ForgotPasswordRequestValidator : AbstractValidator<ForgotPasswordRequest>
{
    public ForgotPasswordRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x).Must(x => string.IsNullOrEmpty(x.PhoneNumber) ^ string.IsNullOrEmpty(x.Email))
            .WithName(string.Empty).WithMessage(_ => l["Validation.EmailOrPhone"]);
        RuleFor(x => x.PhoneNumber).ValidPhone(l).When(x => !string.IsNullOrEmpty(x.PhoneNumber));
        RuleFor(x => x.Email).EmailAddress().When(x => !string.IsNullOrEmpty(x.Email));
    }
}

public sealed class ResetPasswordRequestValidator : AbstractValidator<ResetPasswordRequest>
{
    public ResetPasswordRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.NewPassword).NotEmpty().StrongPassword(l);
        RuleFor(x => x).Must(x => !string.IsNullOrEmpty(x.VerificationToken) ||
                                  (!string.IsNullOrEmpty(x.Email) && !string.IsNullOrEmpty(x.Code)))
            .WithName(string.Empty).WithMessage(_ => l["Validation.EmailOrPhone"]);
    }
}

public sealed class ChangePasswordRequestValidator : AbstractValidator<ChangePasswordRequest>
{
    public ChangePasswordRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.NewPassword).NotEmpty().StrongPassword(l);
    }
}
