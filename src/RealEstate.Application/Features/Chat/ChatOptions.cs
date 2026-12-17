using System.ComponentModel.DataAnnotations;

namespace RealEstate.Application.Features.Chat;

/// <summary>Chat rules (section "Chat"): limits, throttling, link and profanity filtering.</summary>
public sealed class ChatOptions
{
    public const string SectionName = "Chat";

    [Range(100, 4000)] public int MaxMessageLength { get; set; } = 2000;
    [Range(1, 50)] public int MaxImageSizeMb { get; set; } = 10;

    /// <summary>Short burst: at most <see cref="BurstLimit"/> messages per <see cref="BurstWindowSeconds"/> per user.</summary>
    [Range(1, 1000)] public int BurstLimit { get; set; } = 20;
    [Range(1, 600)] public int BurstWindowSeconds { get; set; } = 10;
    /// <summary>Sustained: at most this many messages per hour per user.</summary>
    [Range(1, 10_000)] public int HourlyLimit { get; set; } = 300;

    /// <summary>Lifetime of the signed URLs of private chat images.</summary>
    [Range(5, 1440)] public int AttachmentUrlLifetimeMinutes { get; set; } = 360;

    /// <summary>Extra domains allowed in messages. The site's own domain (Site:PublicUrl) is always allowed.</summary>
    public string[] AllowedLinkHosts { get; set; } = [];

    /// <summary>Link shorteners: always rejected because the real target is hidden.</summary>
    public string[] ShortenerHosts { get; set; } =
    [
        "bit.ly", "tinyurl.com", "t.co", "goo.gl", "ow.ly", "is.gd", "buff.ly", "cutt.ly",
        "rebrand.ly", "shorturl.at", "tiny.cc", "rb.gy", "t.ly", "s.id", "v.gd"
    ];

    /// <summary>Words masked with *** (Arabic and English). Whole-word match, Arabic diacritics / tatweel ignored.</summary>
    public string[] BlockedWords { get; set; } = [];
}
