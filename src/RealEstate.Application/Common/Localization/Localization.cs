using System.Globalization;
using Microsoft.Extensions.Localization;

namespace RealEstate.Application.Common.Localization;

/// <summary>Request culture helpers. The culture is set per request by RequestLocalization (Accept-Language / ?lang=).</summary>
public static class Lang
{
    public const string Arabic = "ar";
    public const string English = "en";
    public static readonly string[] Supported = [Arabic, English];

    public static readonly CultureInfo ArabicCulture = new("ar");
    public static readonly CultureInfo EnglishCulture = new("en");

    /// <summary>True when the current UI culture is Arabic (default).</summary>
    public static bool IsArabic => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName != English;

    public static string Current => IsArabic ? Arabic : English;

    /// <summary>Picks the value for the current language with fallback to the other one.</summary>
    public static string? Pick(string? ar, string? en) => IsArabic ? ar ?? en : en ?? ar;
}

public sealed record BilingualText(string Ar, string En);

/// <summary>Builds the same message in both languages (stored notifications are shown in the user's language later).</summary>
public interface IBilingualTextProvider
{
    BilingualText Get(string key, params object[] args);
    /// <summary>One language only (emails, SMS, push: sent in the recipient's language).</summary>
    string Get(bool arabic, string key, params object[] args);
}

internal sealed class BilingualTextProvider(IStringLocalizer<SharedResource> localizer) : IBilingualTextProvider
{
    public BilingualText Get(string key, params object[] args) =>
        new(Translate(Lang.ArabicCulture, key, args), Translate(Lang.EnglishCulture, key, args));

    public string Get(bool arabic, string key, params object[] args) =>
        Translate(arabic ? Lang.ArabicCulture : Lang.EnglishCulture, key, args);

    private string Translate(CultureInfo culture, string key, object[] args)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = culture;
            // An argument that differs per language (listing title, "Photo") is passed as BilingualText.
            var localizedArgs = args.Select(a => a is BilingualText b ? (culture.Name == Lang.Arabic ? b.Ar : b.En) : a).ToArray();
            return localizer[key, localizedArgs];
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
