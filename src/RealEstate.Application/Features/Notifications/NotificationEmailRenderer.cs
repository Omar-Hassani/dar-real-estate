using System.Net;
using System.Text;
using RealEstate.Application.Common.Localization;

namespace RealEstate.Application.Features.Notifications;

public sealed record RenderedEmail(string Subject, string Html);

/// <summary>
/// One email layout for every notification, in the recipient's language and direction. All fixed texts come from the
/// resource files (Email.*); every dynamic value is HTML-encoded. Inline styles and tables: what email clients support.
/// </summary>
public interface INotificationEmailRenderer
{
    RenderedEmail Render(bool arabic, string recipientName, string title, string? body, string? actionUrl, string settingsUrl);
}

internal sealed class NotificationEmailRenderer(IBilingualTextProvider texts) : INotificationEmailRenderer
{
    private const string Brand = "#008c7e";

    public RenderedEmail Render(bool arabic, string recipientName, string title, string? body, string? actionUrl, string settingsUrl)
    {
        string T(string key, params object[] args) => texts.Get(arabic, key, args);
        static string H(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);

        var dir = arabic ? "rtl" : "ltr";
        var align = arabic ? "right" : "left";
        var lang = arabic ? Lang.Arabic : Lang.English;
        var font = arabic ? "Tahoma, 'Segoe UI', Arial, sans-serif" : "'Segoe UI', Arial, Helvetica, sans-serif";
        var brand = T("Email.Brand");

        var html = new StringBuilder();
        html.Append($"""
            <!doctype html>
            <html lang="{lang}" dir="{dir}">
            <head>
            <meta charset="utf-8">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <meta name="color-scheme" content="light">
            <title>{H(title)}</title>
            </head>
            <body style="margin:0;padding:0;background:#f3f5f4;font-family:{font};color:#1f2a28;">
            <div style="display:none;max-height:0;overflow:hidden;">{H(body)}</div>
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f3f5f4;padding:24px 12px;">
            <tr><td align="center">
            <table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:560px;background:#ffffff;border-radius:12px;overflow:hidden;" dir="{dir}">
            <tr><td style="background:{Brand};padding:18px 24px;text-align:{align};">
            <span style="color:#ffffff;font-size:22px;font-weight:bold;">{H(brand)}</span>
            </td></tr>
            <tr><td style="padding:28px 24px 8px;text-align:{align};">
            <p style="margin:0 0 16px;font-size:15px;color:#4a5856;">{H(T("Email.Greeting", recipientName))}</p>
            <h1 style="margin:0 0 12px;font-size:20px;line-height:1.4;color:#1f2a28;">{H(title)}</h1>
            """);

        if (!string.IsNullOrWhiteSpace(body))
            html.Append($"""<p style="margin:0 0 20px;font-size:15px;line-height:1.7;color:#1f2a28;white-space:pre-line;">{H(body)}</p>""");

        if (!string.IsNullOrEmpty(actionUrl))
            html.Append($"""
                <table role="presentation" cellpadding="0" cellspacing="0" style="margin:8px 0 24px;"><tr>
                <td style="background:{Brand};border-radius:8px;">
                <a href="{H(actionUrl)}" style="display:inline-block;padding:12px 22px;color:#ffffff;text-decoration:none;font-weight:bold;font-size:15px;">{H(T("Email.OpenButton"))}</a>
                </td></tr></table>
                """);

        html.Append($"""
            </td></tr>
            <tr><td style="padding:16px 24px 24px;border-top:1px solid #e3e8e6;text-align:{align};font-size:12px;line-height:1.6;color:#6b7876;">
            <p style="margin:0 0 6px;">{H(T("Email.FooterReason", brand))}</p>
            <a href="{H(settingsUrl)}" style="color:{Brand};">{H(T("Email.ManageNotifications"))}</a>
            </td></tr>
            </table>
            </td></tr>
            </table>
            </body>
            </html>
            """);

        return new RenderedEmail($"{title} | {brand}", html.ToString());
    }
}
