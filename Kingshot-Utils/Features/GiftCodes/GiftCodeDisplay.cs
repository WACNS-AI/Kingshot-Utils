namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>Pure rules for how a code row reads: how urgent its expiry is, which tone its status takes, what "Copy all" joins.</summary>
public static class GiftCodeDisplay
{
    /// <summary>
    /// Under <paramref name="urgentMinutes"/> left is urgent, under <paramref name="soonHours"/> is soon, past the expiry is expired,
    /// no expiry is none. The urgent limit never exceeds the soon one.
    /// </summary>
    public static ExpiryTone ToneOf(DateTime? expiresUtc, DateTime nowUtc, int soonHours, int urgentMinutes)
    {
        if (expiresUtc is not { } exp)
            return ExpiryTone.None;
        var left = exp - nowUtc;
        if (left <= TimeSpan.Zero)
            return ExpiryTone.Expired;
        var soon = TimeSpan.FromHours(Math.Max(0, soonHours));
        var urgent = TimeSpan.FromMinutes(Math.Max(0, urgentMinutes));
        if (urgent > soon)
            urgent = soon;
        return left < urgent ? ExpiryTone.Urgent
            : left < soon ? ExpiryTone.Soon
            : ExpiryTone.Normal;
    }

    /// <summary>The badge class of a redemption status: claimed wins, waiting is info, a retry warns, a refusal loses. No row is "none".</summary>
    public static string StatusClass(string status) =>
        status switch
        {
            "success" or "already" => "k-badge--win",
            "failed" => "k-badge--warn",
            "invalid_id" or "rejected" or "manual" => "k-badge--loss",
            _ => "k-badge--info", // none, queued
        };

    /// <summary>The resource key of the status words: "none" and "queued" are the page's own, the rest the existing per-ID ones.</summary>
    public static string StatusKey(string status) =>
        status switch
        {
            "none" => "GiftCodes.Status.None",
            "queued" => "GiftCodes.Status.Queued",
            _ => "GiftCodes.Me.Status." + status,
        };

    public static bool IsClaimed(string? status) => status is "success" or "already";

    /// <summary>Codes joined for the clipboard, at most <paramref name="max"/>, in the given order.</summary>
    public static string Join(IEnumerable<string> codes, int max, string separator) => string.Join(separator, codes.Take(Math.Max(0, max)));

    /// <summary>"Still works (checked N ago)" shows when the last check is within <paramref name="showHours"/> (0 turns it off).</summary>
    public static bool ShowChecked(DateTime? checkedUtc, DateTime nowUtc, int showHours) =>
        showHours > 0 && checkedUtc is { } c && c <= nowUtc.AddMinutes(1) && nowUtc - c < TimeSpan.FromHours(showHours);

    /// <summary>An expiry check says a code works only when the game accepted it (or said it was already redeemed); a refused ID or captcha is not that.</summary>
    public static bool CheckSucceeded(string? note) =>
        note is not null && (note.StartsWith("Success", StringComparison.Ordinal) || note.StartsWith("AlreadyRedeemed", StringComparison.Ordinal));

    /// <summary>The claimed-by count shows when the owner turned it on and it reaches the minimum (so a count of one never names a person by elimination).</summary>
    public static bool ShowClaimCount(long count, bool enabled, int min) => enabled && count >= Math.Max(1, min);
}
