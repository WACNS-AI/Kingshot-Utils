using System.Globalization;

namespace Kingshot_Utils.Features.Schedule;

/// <summary>The stable item keys and their parts. A key always fits <c>VARCHAR(255)</c>: the name part is cut to <see cref="MaxNameLength"/> characters.</summary>
public static class ScheduleKeys
{
    public const int MaxNameLength = 120;

    private static string Inv(long n) => n.ToString(CultureInfo.InvariantCulture);

    /// <summary>An API event name as a key part: trimmed, lower-cased, inner whitespace collapsed, ':' replaced, cut to <see cref="MaxNameLength"/>.</summary>
    public static string NormalizeName(string? name)
    {
        var parts = (name ?? "").Replace(':', ' ').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var text = string.Join(' ', parts).ToLowerInvariant();
        return text.Length > MaxNameLength ? text[..MaxNameLength].TrimEnd() : text;
    }

    public static long UnixSeconds(DateTime utc) => new DateTimeOffset(DateTime.SpecifyKind(utc, DateTimeKind.Utc)).ToUnixTimeSeconds();

    public static string Api(int kid, string normalizedName, DateTime startUtc) => $"api:{Inv(kid)}:{normalizedName}:{Inv(UnixSeconds(startUtc))}";

    public static string Event(long eventId) => $"evt:{Inv(eventId)}";

    /// <summary>A start a repeat rule has not turned into an event yet.</summary>
    public static string VirtualEvent(long typeId, DateTime startUtc) => $"evt:t{Inv(typeId)}:{Inv(UnixSeconds(startUtc))}";

    public static string Hunt(long huntId) => $"hunt:{Inv(huntId)}";

    public static string Kvk(int kid, int season, int day) => $"kvk:{Inv(kid)}:{Inv(season)}:{Inv(day)}";

    public static string Reset(DateTime resetUtc) => $"reset:{resetUtc.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}";

    /// <summary>The kind a key belongs to, or null for a key that is not one of ours.</summary>
    public static ScheduleKind? KindOf(string? key) =>
        key switch
        {
            null => null,
            _ when key.StartsWith("api:", StringComparison.Ordinal) => ScheduleKind.ApiEvent,
            _ when key.StartsWith("evt:", StringComparison.Ordinal) => ScheduleKind.OwnerEvent,
            _ when key.StartsWith("hunt:", StringComparison.Ordinal) => ScheduleKind.BearHunt,
            _ when key.StartsWith("kvk:", StringComparison.Ordinal) => ScheduleKind.KvkDay,
            _ when key.StartsWith("reset:", StringComparison.Ordinal) => ScheduleKind.DailyReset,
            _ => null,
        };

    /// <summary>The start a key names (api, virtual evt and reset keys carry it), or null.</summary>
    public static DateTime? StartOf(string key)
    {
        var parts = key.Split(':');
        switch (KindOf(key))
        {
            case ScheduleKind.ApiEvent when parts.Length >= 4 && long.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out var api):
                return FromUnix(api);
            case ScheduleKind.OwnerEvent when parts.Length == 3 && long.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var evt):
                return FromUnix(evt);
            case ScheduleKind.DailyReset
                when parts.Length == 2
                    && DateTime.TryParseExact(parts[1], "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var day):
                return DateTime.SpecifyKind(day, DateTimeKind.Utc);
            default:
                return null;
        }
    }

    /// <summary>The kingdom of an <c>api:</c> or <c>kvk:</c> key, or null.</summary>
    public static int? KidOf(string key)
    {
        var parts = key.Split(':');
        return parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var kid) ? kid : null;
    }

    /// <summary>The normalized name part of an <c>api:</c> key, or null.</summary>
    public static string? ApiNameOf(string key)
    {
        var parts = key.Split(':');
        return parts.Length >= 4 && parts[0] == "api" ? string.Join(':', parts[2..^1]) : null;
    }

    private static DateTime? FromUnix(long s) =>
        s is >= 0 and <= 253_402_300_799 ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime : null;
}
