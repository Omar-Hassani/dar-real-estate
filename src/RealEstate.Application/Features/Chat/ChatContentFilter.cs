using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Exceptions;
using RealEstate.Application.Common.Options;

namespace RealEstate.Application.Features.Chat;

/// <summary>Cleans a message body before it is stored: rejects outside / shortened links, masks blocked words.</summary>
public interface IChatContentFilter
{
    /// <summary>Returns the trimmed, masked text, or null when nothing is left. Throws when a forbidden link is found.</summary>
    string? Clean(string? body);
}

internal sealed partial class ChatContentFilter : IChatContentFilter
{
    private const string Mask = "***";
    // Arabic diacritics (tashkeel) and tatweel may be inserted between letters to dodge the word list.
    private const string ArabicNoise = "[\\u064B-\\u0652\\u0640]*";

    private readonly HashSet<string> _allowedHosts;
    private readonly HashSet<string> _shorteners;
    private readonly Regex? _blocked;

    public ChatContentFilter(IOptions<ChatOptions> chat, IOptions<SiteOptions> site)
    {
        var o = chat.Value;
        _shorteners = new HashSet<string>(o.ShortenerHosts.Select(NormalizeHost), StringComparer.OrdinalIgnoreCase);
        _allowedHosts = new HashSet<string>(o.AllowedLinkHosts.Select(NormalizeHost), StringComparer.OrdinalIgnoreCase);
        if (Uri.TryCreate(site.Value.PublicUrl, UriKind.Absolute, out var own)) _allowedHosts.Add(NormalizeHost(own.Host));

        var words = o.BlockedWords.Select(w => w.Trim()).Where(w => w.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (words.Count > 0)
        {
            // Whole words only; an Arabic word may carry a one-letter prefix (و / ف / ب / ل / ك) or "ال" / "يا".
            var alternatives = string.Join("|", words.OrderByDescending(w => w.Length).Select(WordPattern));
            _blocked = new Regex($"(?<![\\w])(?:(?:و|ف|ب|ل|ك)?(?:ال|يا)?)(?:{alternatives})(?![\\w])",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled, TimeSpan.FromMilliseconds(200));
        }
    }

    public string? Clean(string? body)
    {
        if (string.IsNullOrWhiteSpace(body)) return null;
        var text = NormalizeWhitespace(body);
        if (text.Length == 0) return null;

        foreach (Match m in LinkRegex().Matches(text))
        {
            var host = ExtractHost(m.Value);
            if (host is null) continue;
            if (_shorteners.Contains(host)) throw new BusinessRuleException("Chat.ShortLinkNotAllowed");
            if (!IsAllowed(host)) throw new BusinessRuleException("Chat.LinkNotAllowed");
        }

        if (_blocked is not null)
        {
            try { text = _blocked.Replace(text, Mask); }
            catch (RegexMatchTimeoutException) { /* never block a message because of the filter itself */ }
        }
        return text;
    }

    private bool IsAllowed(string host) =>
        _allowedHosts.Contains(host) || _allowedHosts.Any(a => host.EndsWith("." + a, StringComparison.OrdinalIgnoreCase));

    private static string? ExtractHost(string candidate)
    {
        var withScheme = candidate.Contains("://", StringComparison.Ordinal) ? candidate : "http://" + candidate;
        return Uri.TryCreate(withScheme, UriKind.Absolute, out var uri) && uri.Host.Contains('.') ? NormalizeHost(uri.Host) : null;
    }

    private static string NormalizeHost(string host)
    {
        host = host.Trim().TrimEnd('.').ToLowerInvariant();
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    private static string WordPattern(string word)
    {
        var sb = new StringBuilder();
        foreach (var ch in word)
        {
            if (sb.Length > 0 && IsArabicLetter(ch)) sb.Append(ArabicNoise);
            sb.Append(Regex.Escape(ch.ToString()));
        }
        return sb.ToString();
    }

    private static bool IsArabicLetter(char c) => c is >= 'ء' and <= 'ي';

    /// <summary>Trims, collapses runs of spaces and keeps at most two consecutive line breaks.</summary>
    private static string NormalizeWhitespace(string text)
    {
        text = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
        text = SpacesRegex().Replace(text, " ");
        return BlankLinesRegex().Replace(text, "\n\n");
    }

    /// <summary>
    /// http(s):// or www. links, plus bare domains with a common TLD ("example.com/x"). A bare "file.txt" or "3.5" is not a link.
    /// </summary>
    [GeneratedRegex(@"(?:https?://|www\.)[^\s<>""]+|\b[a-z0-9][a-z0-9-]*(?:\.[a-z0-9-]+)*\.(?:com|net|org|info|biz|io|co|me|ly|app|xyz|site|online|store|link|top|sy|tk|ml|ga|cf|gq|ru|cn|de|uk|tr|ae|sa|lb|jo|eg)\b(?:/[^\s<>""]*)?",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 200)]
    private static partial Regex LinkRegex();

    [GeneratedRegex(@"[ \t\f\v ]{2,}")]
    private static partial Regex SpacesRegex();

    [GeneratedRegex(@"\n{3,}")]
    private static partial Regex BlankLinesRegex();
}
