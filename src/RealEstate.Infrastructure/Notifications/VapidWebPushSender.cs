using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Lib.Net.Http.WebPush;
using Lib.Net.Http.WebPush.Authentication;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RealEstate.Application.Features.Notifications;
using WebPushSubscription = Lib.Net.Http.WebPush.PushSubscription;

namespace RealEstate.Infrastructure.Notifications;

/// <summary>
/// Web Push per RFC 8030 / 8291 (aes128gcm) / 8292 (VAPID) — the standard Chrome, Edge, Firefox and Safari 16.4+ accept.
/// The payload uses the Angular service worker's format, so ngsw shows the notification and opens the page on click
/// (onActionClick → navigateLastFocusedOrOpen). Topic lets the push service replace an undelivered older message of the
/// same group (e.g. "3 new messages" replaces "2 new messages" on a phone that was offline).
/// </summary>
internal sealed class VapidWebPushSender : IWebPushSender, IDisposable
{
    private const int MaxBodyLength = 300;       // payloads must stay well under the ~4 KB push limit
    private static readonly TimeSpan TimeToLive = TimeSpan.FromHours(24);

    private readonly PushServiceClient _client;
    private readonly VapidAuthentication _vapid;
    private readonly ILogger<VapidWebPushSender> _logger;

    public VapidWebPushSender(HttpClient http, IOptions<WebPushOptions> options, ILogger<VapidWebPushSender> logger)
    {
        var o = options.Value;
        _vapid = new VapidAuthentication(o.PublicKey!, o.PrivateKey!) { Subject = o.Subject };
        _client = new PushServiceClient(http)
        {
            DefaultAuthentication = _vapid,
            DefaultAuthenticationScheme = VapidAuthenticationScheme.Vapid, // "vapid t=…, k=…" (RFC 8292)
            AutoRetryAfter = false                                         // retries belong to the job queue
        };
        _logger = logger;
    }

    public async Task<PushSendResult> SendAsync(string endpoint, string p256dh, string auth, PushPayload payload, CancellationToken ct)
    {
        var subscription = new WebPushSubscription { Endpoint = endpoint };
        subscription.SetKey(PushEncryptionKeyName.P256DH, p256dh);
        subscription.SetKey(PushEncryptionKeyName.Auth, auth);

        var message = new PushMessage(BuildContent(payload))
        {
            TimeToLive = (int)TimeToLive.TotalSeconds,
            Urgency = payload.Tag?.StartsWith("conversation:", StringComparison.Ordinal) == true
                ? PushMessageUrgency.High
                : PushMessageUrgency.Normal,
            Topic = TopicFor(payload.Tag)
        };

        try
        {
            await _client.RequestPushMessageDeliveryAsync(subscription, message, ct);
            return PushSendResult.Sent;
        }
        catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            // Unsubscribed in the browser or expired: never valid again.
            return PushSendResult.Gone;
        }
        catch (PushServiceClientException ex) when (ex.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Forbidden)
        {
            // Malformed / foreign subscription (e.g. keys from another VAPID key pair): retrying won't help.
            _logger.LogWarning("Push rejected by {Host} with {Status}: {Body}", HostOf(endpoint), (int)ex.StatusCode, ex.Body);
            return PushSendResult.Gone;
        }
        catch (PushServiceClientException ex)
        {
            _logger.LogWarning("Push to {Host} failed with {Status}: {Body}", HostOf(endpoint), (int)ex.StatusCode, ex.Body);
            return PushSendResult.Failed;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogWarning(ex, "Push service {Host} unreachable", HostOf(endpoint));
            return PushSendResult.Failed;
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            // HttpClient timeout (not a shutdown): report this device as failed and carry on with the others, so the
            // results of the devices already reached are saved and a retry does not push to them twice.
            _logger.LogWarning(ex, "Push service {Host} timed out", HostOf(endpoint));
            return PushSendResult.Failed;
        }
    }

    /// <summary>Angular service worker payload: { notification: { title, body, ..., data: { onActionClick } } }.</summary>
    internal static string BuildContent(PushPayload payload)
    {
        // Relative path: ngsw resolves it against its scope (same origin) and focuses an open tab or opens one.
        var path = Uri.TryCreate(payload.Url, UriKind.Absolute, out var uri) ? uri.PathAndQuery : payload.Url;
        var body = payload.Body is { Length: > MaxBodyLength } b ? b[..(MaxBodyLength - 1)] + "…" : payload.Body;
        var open = new { operation = "navigateLastFocusedOrOpen", url = path };

        return JsonSerializer.Serialize(new
        {
            notification = new
            {
                title = payload.Title,
                body,
                icon = "/icons/icon-192.png",
                lang = payload.Lang,
                dir = payload.Lang == "ar" ? "rtl" : "ltr",
                tag = payload.Tag,
                renotify = payload.Tag is not null,   // a replaced notification (same tag) still alerts
                timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                data = new { url = path, onActionClick = new { @default = open } }
            }
        }, JsonSerializerOptions.Web);
    }

    /// <summary>RFC 8030 Topic: at most 32 URL-safe base64 characters → a hash of the group tag.</summary>
    private static string? TopicFor(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return null;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(tag));
        return Convert.ToBase64String(hash, 0, 24).Replace('+', '-').Replace('/', '_').TrimEnd('=');
    }

    private static string HostOf(string endpoint) => Uri.TryCreate(endpoint, UriKind.Absolute, out var u) ? u.Host : "?";

    public void Dispose() => _vapid.Dispose();
}
