using System.Globalization;

namespace Kingshot_Utils.Features;

/// <summary>Unix seconds from the API to the UTC ISO-8601 form that <c>&lt;time data-local datetime&gt;</c> takes.</summary>
public static class UtcTime
{
    /// <summary>"2026-10-26T07:33:20Z", or null when the value is missing or out of range.</summary>
    public static string? Iso(long? unixSeconds)
    {
        if (unixSeconds is not { } s || s < 0 || s > 253_402_300_799)
            return null;
        return DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
    }

    /// <summary>"2026-10-26T07:33:20Z" from a UTC time.</summary>
    public static string Iso(DateTime utc) =>
        DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
