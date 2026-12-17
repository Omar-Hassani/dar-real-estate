using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Interfaces;
using RealEstate.Application.Common.Localization;
using RealEstate.Application.Common.Options;
using RealEstate.Domain.Entities.Interaction;

namespace RealEstate.Application.Features.Notifications;

/// <summary>
/// Section "WebPush" (VAPID). Without both keys, browser push is reported as unavailable and nothing is sent.
/// The private key is a secret: user-secrets in development, a secret store in production — never appsettings.json.
/// </summary>
public sealed class WebPushOptions
{
    public const string SectionName = "WebPush";

    /// <summary>Contact for the push services (mailto: or https: URL), required by VAPID.</summary>
    public string Subject { get; set; } = "mailto:support@example.com";
    /// <summary>P-256 public key, base64url (uncompressed, 65 bytes). Shared with browsers.</summary>
    public string? PublicKey { get; set; }
    /// <summary>P-256 private key, base64url (32 bytes). Secret.</summary>
    public string? PrivateKey { get; set; }

    /// <summary>
    /// The server POSTs to the endpoint a browser gives it, so only real push services are accepted (no SSRF to
    /// internal hosts). A host matches exactly or as a subdomain.
    /// </summary>
    public string[] AllowedEndpointHosts { get; set; } =
    [
        "fcm.googleapis.com",               // Chrome, Edge (Chromium), Android, Opera, Samsung
        "push.services.mozilla.com",        // Firefox (updates.push.services.mozilla.com)
        "notify.windows.com",               // Edge legacy / Windows (wns2-*.notify.windows.com)
        "push.apple.com"                    // Safari / iOS 16.4+ (web.push.apple.com)
    ];

    /// <summary>
    /// Development / automated tests only: extra hosts (e.g. "localhost" for a local mock push service). Separate from
    /// <see cref="AllowedEndpointHosts"/> because configuration arrays merge by index (an override would replace FCM).
    /// </summary>
    public string[] AdditionalEndpointHosts { get; set; } = [];

    /// <summary>Development / automated tests only: accept http:// endpoints (with a local mock push service).</summary>
    public bool AllowInsecureEndpoints { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(PublicKey) && !string.IsNullOrWhiteSpace(PrivateKey);
}

public sealed record PushKeysDto(string P256dh, string Auth);

/// <summary>Body of PushSubscription.toJSON() in the browser (+ optional user agent).</summary>
public sealed record PushSubscriptionRequest(string Endpoint, PushKeysDto Keys, string? UserAgent);

public sealed record UnsubscribePushRequest(string Endpoint);

public sealed record PushConfigDto(bool Enabled, string? PublicKey);

public sealed record PushTestResultDto(int Sent, int Removed);

public sealed class PushSubscriptionRequestValidator : AbstractValidator<PushSubscriptionRequest>
{
    public PushSubscriptionRequestValidator()
    {
        RuleFor(x => x.Endpoint).NotEmpty().MaximumLength(1000);
        RuleFor(x => x.Keys).NotNull();
        // P-256 public key = 65 bytes → 87 base64url chars; auth secret = 16 bytes → 22 chars.
        RuleFor(x => x.Keys.P256dh).Must(k => DecodedLength(k) == 65).When(x => x.Keys is not null);
        RuleFor(x => x.Keys.Auth).Must(k => DecodedLength(k) == 16).When(x => x.Keys is not null);
        RuleFor(x => x.UserAgent).MaximumLength(300);
    }

    internal static int DecodedLength(string? base64Url)
    {
        if (string.IsNullOrWhiteSpace(base64Url)) return -1;
        var s = base64Url.Trim().Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        try { return Convert.FromBase64String(s).Length; }
        catch (FormatException) { return -1; }
    }
}

/// <summary>Browser push subscriptions of the current user (one row per browser / device).</summary>
public interface IPushSubscriptionService
{
    PushConfigDto GetConfig();
    Task SubscribeAsync(Guid userId, PushSubscriptionRequest request, CancellationToken ct);
    Task UnsubscribeAsync(Guid userId, string endpoint, CancellationToken ct);
    /// <summary>Sends a test notification to all my devices right away (no stored notification).</summary>
    Task<PushTestResultDto> SendTestAsync(Guid userId, CancellationToken ct);
}

public sealed class PushSubscriptionService(
    IApplicationDbContext db,
    IWebPushSender push,
    IBilingualTextProvider texts,
    IOptions<WebPushOptions> options,
    IOptions<SiteOptions> site,
    TimeProvider clock) : IPushSubscriptionService
{
    private const int MaxDevicesPerUser = 20;
    private readonly WebPushOptions _o = options.Value;

    public PushConfigDto GetConfig() => new(_o.IsConfigured, _o.IsConfigured ? _o.PublicKey : null);

    public async Task SubscribeAsync(Guid userId, PushSubscriptionRequest request, CancellationToken ct)
    {
        if (!_o.IsConfigured) throw new BusinessRuleException("Push.Disabled");
        var endpoint = request.Endpoint.Trim();
        if (!IsAllowedEndpoint(endpoint)) throw new BusinessRuleException("Push.InvalidEndpoint");

        var now = clock.GetUtcNow().UtcDateTime;
        // The same browser re-subscribing (new keys) or another account signing in on it: one row per endpoint.
        var existing = await db.PushSubscriptions.FirstOrDefaultAsync(s => s.Endpoint == endpoint, ct);
        if (existing is null)
        {
            if (await db.PushSubscriptions.CountAsync(s => s.UserId == userId, ct) >= MaxDevicesPerUser)
            {
                // Oldest unused device makes room (browsers often lose subscriptions silently).
                var oldest = await db.PushSubscriptions.Where(s => s.UserId == userId)
                    .OrderBy(s => s.LastUsedAt ?? s.CreatedAt).FirstAsync(ct);
                db.PushSubscriptions.Remove(oldest);
            }
            db.PushSubscriptions.Add(new PushSubscription
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                Endpoint = endpoint,
                P256dh = request.Keys.P256dh.Trim(),
                Auth = request.Keys.Auth.Trim(),
                UserAgent = Truncate(request.UserAgent, 300),
                CreatedAt = now
            });
        }
        else
        {
            existing.UserId = userId;
            existing.P256dh = request.Keys.P256dh.Trim();
            existing.Auth = request.Keys.Auth.Trim();
            existing.UserAgent = Truncate(request.UserAgent, 300);
            existing.FailureCount = 0;
        }

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Two tabs registering the same browser at once: the unique endpoint index kept one row.
            if (!await db.PushSubscriptions.AnyAsync(s => s.Endpoint == endpoint, ct)) throw;
        }
    }

    public Task UnsubscribeAsync(Guid userId, string endpoint, CancellationToken ct) =>
        db.PushSubscriptions.Where(s => s.UserId == userId && s.Endpoint == endpoint.Trim()).ExecuteDeleteAsync(ct);

    public async Task<PushTestResultDto> SendTestAsync(Guid userId, CancellationToken ct)
    {
        if (!_o.IsConfigured) throw new BusinessRuleException("Push.Disabled");
        var subscriptions = await db.PushSubscriptions.Where(s => s.UserId == userId).ToListAsync(ct);
        if (subscriptions.Count == 0) throw new BusinessRuleException("Push.NoDevices");

        var arabic = Lang.IsArabic;
        var lang = arabic ? Lang.Arabic : Lang.English;
        var payload = new PushPayload(
            texts.Get(arabic, "Push.Test.Title"),
            texts.Get(arabic, "Push.Test.Body"),
            $"{site.Value.PublicUrl.TrimEnd('/')}/{lang}{NotificationDeliveryService.SettingsPath}",
            "push-test",
            lang);

        int sent = 0, removed = 0;
        foreach (var subscription in subscriptions)
        {
            switch (await push.SendAsync(subscription.Endpoint, subscription.P256dh, subscription.Auth, payload, ct))
            {
                case PushSendResult.Sent:
                    sent++;
                    subscription.LastUsedAt = clock.GetUtcNow().UtcDateTime;
                    subscription.FailureCount = 0;
                    break;
                case PushSendResult.Gone:
                    removed++;
                    db.PushSubscriptions.Remove(subscription);
                    break;
                default:
                    subscription.FailureCount++;
                    break;
            }
        }
        await db.SaveChangesAsync(ct);
        return new PushTestResultDto(sent, removed);
    }

    private bool IsAllowedEndpoint(string endpoint)
    {
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps && !(_o.AllowInsecureEndpoints && uri.Scheme == Uri.UriSchemeHttp)) return false;
        var host = uri.Host.ToLowerInvariant();
        return _o.AllowedEndpointHosts.Concat(_o.AdditionalEndpointHosts).Any(h =>
        {
            var allowed = h.Trim().ToLowerInvariant();
            return host == allowed || host.EndsWith("." + allowed, StringComparison.Ordinal);
        });
    }

    private static string? Truncate(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];
}
