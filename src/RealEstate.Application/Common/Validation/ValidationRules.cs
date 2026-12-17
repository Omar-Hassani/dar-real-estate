using FluentValidation;
using Microsoft.Extensions.Localization;
using RealEstate.Domain.ValueObjects;

namespace RealEstate.Application.Common.Validation;

/// <summary>Reusable FluentValidation rules with localized messages.</summary>
public static class ValidationRules
{
    public static IRuleBuilderOptions<T, string?> ValidPhone<T>(this IRuleBuilder<T, string?> rule, IStringLocalizer l) =>
        rule.Must(p => PhoneNumber.TryParse(p, out _)).WithMessage(_ => l["Validation.PhoneInvalid"]);

    /// <summary>Min 8 chars, at least one letter and one digit (mirrors the Identity password options).</summary>
    public static IRuleBuilderOptions<T, string?> StrongPassword<T>(this IRuleBuilder<T, string?> rule, IStringLocalizer l) =>
        rule.Must(p => p is { Length: >= 8 and <= 100 } && p.Any(char.IsLetter) && p.Any(char.IsDigit))
            .WithMessage(_ => l["Validation.PasswordPolicy"]);

    public static IRuleBuilderOptions<T, string?> ValidUrl<T>(this IRuleBuilder<T, string?> rule, IStringLocalizer l) =>
        rule.Must(u => u is null || (Uri.TryCreate(u, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"))
            .WithMessage(_ => l["Validation.Url"]);
}
