using System.Text;
using System.Text.RegularExpressions;

namespace RealEstate.Domain.ValueObjects;

/// <summary>
/// Phone number normalized to E.164 (+9639XXXXXXXX).
/// Accepts Syrian local formats (0933 123 456, 933123456, 00963..., 963...) and international numbers (Syrians abroad).
/// Arabic-Indic digits (٠٩٣٣...) are converted.
/// </summary>
public sealed partial record PhoneNumber
{
    public string Value { get; }
    public bool IsSyrian => Value.StartsWith("+963", StringComparison.Ordinal);

    private PhoneNumber(string value) => Value = value;

    public static bool TryParse(string? input, out PhoneNumber? phone)
    {
        phone = null;
        if (string.IsNullOrWhiteSpace(input)) return false;

        var sb = new StringBuilder(input.Length);
        foreach (var ch in input.Trim())
        {
            if (ch is >= '٠' and <= '٩') sb.Append((char)('0' + (ch - '٠')));       // Arabic-Indic
            else if (ch is >= '۰' and <= '۹') sb.Append((char)('0' + (ch - '۰')));  // Persian
            else if (char.IsAsciiDigit(ch) || (ch == '+' && sb.Length == 0)) sb.Append(ch);
            else if (ch is ' ' or '-' or '(' or ')' or '.') continue;
            else return false;
        }

        var s = sb.ToString();
        if (s.StartsWith("00", StringComparison.Ordinal)) s = "+" + s[2..];

        if (!s.StartsWith('+'))
        {
            if (s.StartsWith("09", StringComparison.Ordinal) && s.Length == 10) s = "+963" + s[1..];      // 0933123456
            else if (s.StartsWith('9') && s.Length == 9) s = "+963" + s;                                 // 933123456
            else if (s.StartsWith("963", StringComparison.Ordinal)) s = "+" + s;                         // 963933123456
            else return false;
        }

        if (s.StartsWith("+963", StringComparison.Ordinal))
        {
            if (!SyrianMobile().IsMatch(s)) return false;
        }
        else if (!International().IsMatch(s)) return false;

        phone = new PhoneNumber(s);
        return true;
    }

    public static PhoneNumber Parse(string input) =>
        TryParse(input, out var p) ? p! : throw new FormatException($"Invalid phone number '{input}'.");

    /// <summary>Returns the E.164 form, or null when invalid.</summary>
    public static string? Normalize(string? input) => TryParse(input, out var p) ? p!.Value : null;

    public override string ToString() => Value;

    [GeneratedRegex(@"^\+9639\d{8}$")]
    private static partial Regex SyrianMobile();

    [GeneratedRegex(@"^\+[1-9]\d{7,14}$")]
    private static partial Regex International();
}
