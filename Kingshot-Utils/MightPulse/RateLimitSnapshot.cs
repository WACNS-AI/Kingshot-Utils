using System.Globalization;
using System.Net.Http.Headers;

namespace Kingshot_Utils.MightPulse;

public sealed record RateLimitSnapshot(
    int? LimitMinute,
    int? RemainingMinute,
    DateTimeOffset? ResetMinute,
    int? LimitDay,
    int? RemainingDay,
    DateTimeOffset? ResetDay)
{
    /// <summary>Returns null when the response carries none of the X-RateLimit-* headers.</summary>
    public static RateLimitSnapshot? FromHeaders(HttpResponseHeaders h)
    {
        var snap = new RateLimitSnapshot(
            Int(h, "X-RateLimit-Limit-Minute"), Int(h, "X-RateLimit-Remaining-Minute"), Reset(h, "X-RateLimit-Reset-Minute"),
            Int(h, "X-RateLimit-Limit-Day"), Int(h, "X-RateLimit-Remaining-Day"), Reset(h, "X-RateLimit-Reset-Day"));
        return snap == new RateLimitSnapshot(null, null, null, null, null, null) ? null : snap;
    }

    private static string? First(HttpResponseHeaders h, string name) =>
        h.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;

    private static int? Int(HttpResponseHeaders h, string name) =>
        int.TryParse(First(h, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Accepts Unix epoch seconds or an ISO/HTTP date.</summary>
    private static DateTimeOffset? Reset(HttpResponseHeaders h, string name)
    {
        var s = First(h, name);
        if (s is null) return null;
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch))
            return DateTimeOffset.FromUnixTimeSeconds(epoch);
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }
}
