namespace RealEstate.Application.Common.Localization;

/// <summary>
/// IANA time-zone lookup used for quiet hours and scheduled jobs.
/// Syria has been on permanent UTC+3 (no DST) since 26 October 2022, but outdated OS time-zone data (seen on Windows
/// "Syria Standard Time") still applies UTC+2 in winter. Asia/Damascus is therefore pinned to a fixed UTC+3 zone,
/// which is exact for every present and future instant this platform schedules.
/// </summary>
public static class TimeZones
{
    public const string Damascus = "Asia/Damascus";

    public static readonly TimeZoneInfo Syria =
        TimeZoneInfo.CreateCustomTimeZone(Damascus, TimeSpan.FromHours(3), "Syria (UTC+03:00)", "Syria Time");

    public static bool IsValid(string? id) =>
        !string.IsNullOrWhiteSpace(id) && (id == Damascus || TimeZoneInfo.TryFindSystemTimeZoneById(id, out _));

    /// <summary>The zone for <paramref name="id"/>; Syria when unknown (the platform's home zone).</summary>
    public static TimeZoneInfo Resolve(string? id)
    {
        if (string.IsNullOrWhiteSpace(id) || id == Damascus) return Syria;
        return TimeZoneInfo.TryFindSystemTimeZoneById(id, out var zone) ? zone : Syria;
    }
}
