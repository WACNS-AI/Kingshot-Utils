using System.Globalization;
using System.Net.Http.Headers;

namespace Kingshot_Utils.MightPulse;

public sealed record RateLimitSnapshot(
    int? LimitMinute,
    int? RemainingMinute,
    DateTimeOffset? ResetMinute,
    int? LimitDay,
    int? RemainingDay,
    DateTimeOffset? ResetDay
)
{
    public int? RemainingDailyAt(DateTimeOffset now) => ResetDay <= now ? LimitDay : RemainingDay;

    /// <summary>Returns null when the response carries none of the X-RateLimit-* headers.</summary>
    public static RateLimitSnapshot? FromHeaders(HttpResponseHeaders h)
    {
        var snap = new RateLimitSnapshot(
            Int(h, "X-RateLimit-Limit-Minute"),
            Int(h, "X-RateLimit-Remaining-Minute"),
            Reset(h, "X-RateLimit-Reset-Minute"),
            Int(h, "X-RateLimit-Limit-Day"),
            Int(h, "X-RateLimit-Remaining-Day"),
            Reset(h, "X-RateLimit-Reset-Day")
        );
        return snap == new RateLimitSnapshot(null, null, null, null, null, null) ? null : snap;
    }

    private static string? First(HttpResponseHeaders h, string name) => h.TryGetValues(name, out var v) ? v.FirstOrDefault() : null;

    private static int? Int(HttpResponseHeaders h, string name) =>
        int.TryParse(First(h, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null;

    /// <summary>Accepts Unix epoch seconds or an ISO/HTTP date.</summary>
    private static DateTimeOffset? Reset(HttpResponseHeaders h, string name)
    {
        var s = First(h, name);
        if (s is null)
            return null;
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var epoch))
            // Out-of-range epochs (garbage from the server) must not throw out of the client.
            return epoch is >= -62135596800L and <= 253402300799L ? DateTimeOffset.FromUnixTimeSeconds(epoch) : null;
        return DateTimeOffset.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var d) ? d : null;
    }
}
