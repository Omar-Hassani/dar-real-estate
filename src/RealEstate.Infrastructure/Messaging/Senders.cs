using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Domain.Enums;
using RealEstate.Infrastructure.Options;

namespace RealEstate.Infrastructure.Messaging;

/// <summary>
/// DEVELOPMENT ONLY: writes the SMS (including the OTP code) to the log instead of sending it.
/// Replace with a real provider (Syriatel / MTN SMS gateway, WhatsApp Business API...) behind the same interface.
/// </summary>
public sealed class LoggingSmsSender(ILogger<LoggingSmsSender> logger) : ISmsSender
{
    public Task SendAsync(string phoneNumber, string message, OtpChannel channel, CancellationToken ct)
    {
        logger.LogWarning("[DEV {Channel}] To {Phone}: {Message}", channel, phoneNumber, message);
        return Task.CompletedTask;
    }
}

/// <summary>
/// DEVELOPMENT ONLY: logs the email; with Email:DevOutputDirectory set, also saves it as an .html file to open in a browser.
/// </summary>
public sealed class LoggingEmailSender(IOptions<EmailOptions> options, ILogger<LoggingEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct)
    {
        var directory = options.Value.DevOutputDirectory;
        if (string.IsNullOrWhiteSpace(directory))
        {
            logger.LogWarning("[DEV EMAIL] To {To} | {Subject} | {Body}", to, subject, htmlBody);
            return;
        }

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, $"{DateTime.UtcNow:yyyyMMdd-HHmmssfff}-{Guid.NewGuid():N}.html");
        await File.WriteAllTextAsync(path, htmlBody, ct);
        logger.LogWarning("[DEV EMAIL] To {To} | {Subject} | saved to {Path}", to, subject, Path.GetFullPath(path));
    }
}

public sealed class SmtpEmailSender(IOptions<EmailOptions> options, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public async Task SendAsync(string to, string subject, string htmlBody, CancellationToken ct)
    {
        var o = options.Value;
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(o.FromName, o.FromAddress));
        message.To.Add(MailboxAddress.Parse(to));
        message.Subject = subject;
        message.Body = new BodyBuilder { HtmlBody = htmlBody }.ToMessageBody();

        using var client = new SmtpClient();
        await client.ConnectAsync(o.Host ?? throw new InvalidOperationException("Email:Host is not configured."), o.Port, o.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.Auto, ct);
        if (!string.IsNullOrEmpty(o.Username)) await client.AuthenticateAsync(o.Username, o.Password ?? string.Empty, ct);
        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
        logger.LogInformation("Email '{Subject}' sent", subject);
    }
}
