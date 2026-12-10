using System.Globalization;

namespace Kingshot_Utils.Features.ShareChat;

/// <summary>Time text for chat messages: UTC first, then each zone of the context (chat apps cannot convert zones for the reader).</summary>
public static class ChatTime
{
    /// <summary>"Sat 6 Dec, 18:00", invariant, so every chat reads the same whatever the sender's culture.</summary>
    public const string DayFormat = "ddd d MMM, HH:mm";

    public static bool TryZone(string id, out TimeZoneInfo zone)
    {
        zone = TimeZoneInfo.Utc;
        try
        {
            zone = TimeZoneInfo.FindSystemTimeZoneById(id);
            return true;
        }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>"Sat 6 Dec, 18:00 UTC · 20:00 Cairo": the instant in UTC, then in each zone that resolves. A UTC zone is not repeated.</summary>
    public static string Line(DateTime utc, IEnumerable<string> zoneIds)
    {
        var at = DateTime.SpecifyKind(utc, DateTimeKind.Utc);
        var parts = new List<string> { at.ToString(DayFormat, CultureInfo.InvariantCulture) + " UTC" };
        foreach (var id in zoneIds.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (IsUtc(id) || !TryZone(id, out var zone))
                continue;
            parts.Add(TimeZoneInfo.ConvertTimeFromUtc(at, zone).ToString("HH:mm", CultureInfo.InvariantCulture) + " " + CityName(id));
        }
        return string.Join(" · ", parts);
    }

    /// <summary>Seconds since the Unix epoch, for Discord's <c>&lt;t:UNIX:F&gt;</c> tag.</summary>
    public static long Unix(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    private static bool IsUtc(string id) =>
        string.Equals(id, "UTC", StringComparison.OrdinalIgnoreCase) || string.Equals(id, "Etc/UTC", StringComparison.OrdinalIgnoreCase);

    /// <summary>"Africa/Cairo" reads as "Cairo".</summary>
    public static string CityName(string id)
    {
        var slash = id.LastIndexOf('/');
        return (slash >= 0 ? id[(slash + 1)..] : id).Replace('_', ' ');
    }
}
