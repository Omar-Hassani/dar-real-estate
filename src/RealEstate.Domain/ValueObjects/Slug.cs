using System.Text;

namespace RealEstate.Domain.ValueObjects;

/// <summary>URL slug generator with Arabic → Latin transliteration ("شقة للبيع في المزة" → "shqa-llbya-fy-almzza").</summary>
public static class Slug
{
    private const int MaxLength = 80;

    private static readonly Dictionary<char, string> Arabic = new()
    {
        ['ا'] = "a", ['أ'] = "a", ['إ'] = "i", ['آ'] = "a", ['ٱ'] = "a", ['ب'] = "b", ['ت'] = "t", ['ث'] = "th",
        ['ج'] = "j", ['ح'] = "h", ['خ'] = "kh", ['د'] = "d", ['ذ'] = "dh", ['ر'] = "r", ['ز'] = "z", ['س'] = "s",
        ['ش'] = "sh", ['ص'] = "s", ['ض'] = "d", ['ط'] = "t", ['ظ'] = "z", ['ع'] = "a", ['غ'] = "gh", ['ف'] = "f",
        ['ق'] = "q", ['ك'] = "k", ['ل'] = "l", ['م'] = "m", ['ن'] = "n", ['ه'] = "h", ['و'] = "w", ['ي'] = "y",
        ['ى'] = "a", ['ة'] = "a", ['ؤ'] = "u", ['ئ'] = "e", ['ء'] = "", ['ـ'] = ""
    };

    public static string Generate(string? text, string fallback = "listing")
    {
        if (string.IsNullOrWhiteSpace(text)) return fallback;

        var sb = new StringBuilder(text.Length * 2);
        foreach (var raw in text.Trim().ToLowerInvariant())
        {
            var ch = raw is >= '٠' and <= '٩' ? (char)('0' + (raw - '٠')) : raw;

            if (Arabic.TryGetValue(ch, out var latin)) sb.Append(latin);
            else if (ch is >= 'a' and <= 'z' or >= '0' and <= '9') sb.Append(ch);
            else if (ch is >= 'ً' and <= 'ْ') continue; // Arabic diacritics (tashkeel)
            else if (sb.Length > 0 && sb[^1] != '-') sb.Append('-');
        }

        var slug = sb.ToString().Trim('-');
        if (slug.Length > MaxLength) slug = slug[..MaxLength].TrimEnd('-');
        return slug.Length == 0 ? fallback : slug;
    }
}
