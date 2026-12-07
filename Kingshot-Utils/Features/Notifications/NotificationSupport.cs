using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>Arguments are stored as JSON and read back as plain text values; the renderer fills placeholders from them.</summary>
public static class NotificationJson
{
    public static string Serialize(IReadOnlyDictionary<string, object?>? args) =>
        args is null || args.Count == 0 ? "{}" : JsonSerializer.Serialize(args);

    /// <summary>Reads a stored object into text values: strings as they are, numbers and booleans in invariant form, arrays joined with ", ", null left out.</summary>
    public static Dictionary<string, string> Read(string? json)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(json))
            return result;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return result;
            foreach (var p in doc.RootElement.EnumerateObject())
            {
                var text = Text(p.Value);
                if (text is not null)
                    result[p.Name] = text;
            }
        }
        catch (JsonException)
        {
            // A damaged row renders with no arguments (the renderer never shows a raw placeholder).
        }

        return result;
    }

    /// <summary>The items of an array argument (empty for anything else), for merging batches.</summary>
    public static List<string> ReadItems(string? json, string name)
    {
        var items = new List<string>();
        if (string.IsNullOrWhiteSpace(json))
            return items;
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var v))
            {
                if (v.ValueKind == JsonValueKind.Array)
                    items.AddRange(v.EnumerateArray().Select(Text).OfType<string>());
                else if (Text(v) is { } one)
                    items.Add(one);
            }
        }
        catch (JsonException) { }

        return items;
    }

    private static string? Text(JsonElement v) =>
        v.ValueKind switch
        {
            JsonValueKind.String => v.GetString(),
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Array => string.Join(", ", v.EnumerateArray().Select(Text).OfType<string>()),
            _ => null,
        };
}

/// <summary>Quiet-hours arithmetic: when is a moment inside the user's window, and when does the window end.</summary>
public static class QuietHours
{
    public const int MinutesPerDay = 1440;

    /// <summary>The UTC moment the quiet window ends, or null when <paramref name="utcNow"/> is not inside it (or start equals end: no quiet hours).</summary>
    public static DateTime? DeferUntil(DateTime utcNow, string? timeZoneId, string fallbackZoneId, int startMin, int endMin)
    {
        if (startMin == endMin)
            return null;
        var zone = Zone(timeZoneId) ?? Zone(fallbackZoneId) ?? TimeZoneInfo.Utc;
        var utc = DateTime.SpecifyKind(utcNow, DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, zone);
        var minutes = local.Hour * 60 + local.Minute;
        var wraps = startMin > endMin;
        var inside = wraps ? minutes >= startMin || minutes < endMin : minutes >= startMin && minutes < endMin;
        if (!inside)
            return null;

        var end = local.Date.AddMinutes(endMin);
        if (wraps && minutes >= startMin)
            end = end.AddDays(1);
        // A wall-clock minute that does not exist on a DST-change day starts at the next valid minute.
        for (var guard = 0; guard < 180 && zone.IsInvalidTime(end); guard++)
            end = end.AddMinutes(1);
        var endUtc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(end, DateTimeKind.Unspecified), zone);
        return endUtc > utc ? endUtc : utc.AddMinutes(1);
    }

    /// <summary>The zone for an IANA id, or null when it is empty or unknown.</summary>
    public static TimeZoneInfo? Zone(string? id)
    {
        if (string.IsNullOrWhiteSpace(id))
            return null;
        try
        {
            return TimeZoneInfo.FindSystemTimeZoneById(id);
        }
        catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return null;
        }
    }
}

/// <summary>
/// Whether a player may be named in or targeted by a notification. It asks the privacy facade (<see cref="Privacy.IPlayerPrivacy"/>);
/// the notification surface always drops an opted-out player.
/// </summary>
public interface INotifyPrivacy
{
    /// <summary>Of <paramref name="governorIds"/>, the ones that are opted out.</summary>
    Task<IReadOnlySet<string>> OptedOutAsync(IReadOnlyCollection<string> governorIds, CancellationToken ct);
}

[Privacy.ListsPlayers(Privacy.PrivacySurface.Notification)]
public sealed class NotifyPrivacy(Privacy.IPlayerPrivacy privacy) : INotifyPrivacy
{
    public async Task<IReadOnlySet<string>> OptedOutAsync(IReadOnlyCollection<string> governorIds, CancellationToken ct)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in governorIds.Distinct())
            if (await privacy.IsOptedOutAsync(Privacy.PlayerRef.OfGovernor(id), ct).ConfigureAwait(false))
                result.Add(id);
        return result;
    }
}

/// <summary>Choice of a culture for a recipient: their saved language when the site offers it, otherwise the site default.</summary>
public static class NotifyCultures
{
    public static string For(string? userCulture, SiteSettings s)
    {
        var name = string.IsNullOrWhiteSpace(userCulture) ? null : userCulture.Split('-')[0].ToLowerInvariant();
        if (name is not null && s.EnabledCultures.Any(c => string.Equals(c.Split('-')[0], name, StringComparison.OrdinalIgnoreCase)))
            return name;
        var def = string.IsNullOrWhiteSpace(s.DefaultCulture) ? "en" : s.DefaultCulture.Split('-')[0].ToLowerInvariant();
        return def;
    }

    public static bool IsRtl(string culture)
    {
        try
        {
            return CultureInfo.GetCultureInfo(culture).TextInfo.IsRightToLeft;
        }
        catch (CultureNotFoundException)
        {
            return false;
        }
    }
}
