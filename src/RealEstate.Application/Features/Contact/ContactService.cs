using System.Net;
using System.Text;
using FluentValidation;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Common.Validation;

namespace RealEstate.Application.Features.Contact;

public enum ContactTopic : byte
{
    General = 1,
    ListingIssue = 2,
    Account = 3,
    Agencies = 4,
    Feedback = 5
}

public sealed record ContactRequest(string Name, string? Email, string? Phone, ContactTopic Topic, string Message);

public sealed class ContactRequestValidator : AbstractValidator<ContactRequest>
{
    public ContactRequestValidator(IStringLocalizer<SharedResource> l)
    {
        RuleFor(x => x.Name).NotEmpty().MinimumLength(2).MaximumLength(100);
        RuleFor(x => x.Email).EmailAddress().MaximumLength(256).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Phone).ValidPhone(l).When(x => !string.IsNullOrWhiteSpace(x.Phone));
        RuleFor(x => x).Must(x => !string.IsNullOrWhiteSpace(x.Email) || !string.IsNullOrWhiteSpace(x.Phone))
            .OverridePropertyName("email").WithMessage(_ => l["Validation.ContactMethodRequired"]);
        RuleFor(x => x.Topic).IsInEnum();
        RuleFor(x => x.Message).NotEmpty().MinimumLength(10).MaximumLength(3000);
    }
}

public interface IContactService
{
    Task SendAsync(ContactRequest request, CancellationToken ct);
}

/// <summary>Forwards the contact form to the support inbox. Everything the visitor typed is HTML-encoded.</summary>
public sealed class ContactService(
    IEmailSender email,
    ICurrentUserService currentUser,
    IOptions<SiteOptions> site,
    TimeProvider clock) : IContactService
{
    public async Task SendAsync(ContactRequest request, CancellationToken ct)
    {
        static string E(string? value) => WebUtility.HtmlEncode(value?.Trim() ?? "");

        var body = new StringBuilder()
            .Append("<h2>Contact form — ").Append(E(request.Topic.ToString())).Append("</h2>")
            .Append("<p><b>Name:</b> ").Append(E(request.Name)).Append("</p>")
            .Append("<p><b>Email:</b> ").Append(E(request.Email)).Append("</p>")
            .Append("<p><b>Phone:</b> ").Append(E(request.Phone)).Append("</p>")
            .Append("<p><b>Signed-in user:</b> ").Append(E(currentUser.UserId?.ToString() ?? "-")).Append("</p>")
            .Append("<p><b>Sent:</b> ").Append(clock.GetUtcNow().ToString("u")).Append("</p>")
            .Append("<hr><p style=\"white-space:pre-line\">").Append(E(request.Message)).Append("</p>")
            .ToString();

        // Subject is plain text: strip line breaks so it cannot inject headers.
        var subject = $"[Contact/{request.Topic}] {request.Name.Trim().Replace('\r', ' ').Replace('\n', ' ')}";
        if (subject.Length > 150) subject = subject[..150];

        await email.SendAsync(site.Value.SupportEmail, subject, body, ct);
    }
}
