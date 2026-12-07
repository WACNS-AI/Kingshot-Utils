using System.Globalization;
using System.Text;

namespace Kingshot_Utils.Features.Changelog;

/// <summary>
/// The <c>kc_seen</c> cookie of a signed-out visitor: <c>key:epochMinutes;key:epochMinutes</c>, at most <see cref="MaxKeys"/> keys and
/// <see cref="MaxBytes"/> bytes (the oldest are dropped). It holds no personal data, only which menu items were looked at and when.
/// A value that does not parse is treated as empty; it never throws.
/// </summary>
public static class SeenCookie
{
    public const string Name = "kc_seen";
    public const int MaxKeys = 20;
    public const int MaxBytes = 600;

    private static readonly DateTime Epoch = new(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static IReadOnlyDictionary<string, DateTime> Parse(string? value)
    {
        var seen = new Dictionary<string, DateTime>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(value) || value.Length > MaxBytes * 2)
            return seen;
        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var colon = part.IndexOf(':');
            if (colon <= 0 || colon == part.Length - 1)
                continue;
            var key = part[..colon];
            if (!IsKey(key) || !long.TryParse(part[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) || minutes > 100_000_000_000)
                continue;
            seen[key] = Epoch.AddMinutes(minutes);
            if (seen.Count >= MaxKeys)
                break;
        }

        return seen;
    }

    /// <summary>The cookie value for the map: newest first, cut to <see cref="MaxKeys"/> keys and <see cref="MaxBytes"/> bytes.</summary>
    public static string Write(IReadOnlyDictionary<string, DateTime> seen)
    {
        var parts = new List<string>();
        var bytes = 0;
        foreach (var (key, at) in seen.Where(kv => IsKey(kv.Key)).OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal).Take(MaxKeys))
        {
            var part = key + ":" + Minutes(at).ToString(CultureInfo.InvariantCulture);
            var size = Encoding.UTF8.GetByteCount(part) + (parts.Count > 0 ? 1 : 0);
            if (bytes + size > MaxBytes)
                break;
            parts.Add(part);
            bytes += size;
        }

        return string.Join(';', parts);
    }

    /// <summary>The time rounded UP to a whole minute, so a visit never looks older than an entry published in the same minute before it.</summary>
    public static long Minutes(DateTime utc) => (long)Math.Ceiling((utc.ToUniversalTime() - Epoch).TotalMinutes);

    private static bool IsKey(string key) => key.Length is > 0 and <= 40 && key.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');
}
