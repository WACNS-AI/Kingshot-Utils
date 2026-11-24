using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Admin;

/// <summary>Maps the old <c>/admin?tab=...</c> addresses to the owner pages that replaced them.</summary>
public static class AdminLegacyRoutes
{
    private static readonly string[] DoneCodes = ["saved", "cache", "cached-on", "cached-off", "password"];

    /// <summary>
    /// The new address for an old tab URL, or null when the tab is not one of the four old tabs. Only <c>done</c> (whitelisted)
    /// and <c>conn</c> (a known connection status) are carried over; nothing else from the query is forwarded.
    /// </summary>
    public static string? TargetFor(string? tab, string? done, string? conn)
    {
        var target = tab switch
        {
            _ when string.Equals(tab, "settings", StringComparison.OrdinalIgnoreCase) => "/admin/settings",
            _ when string.Equals(tab, "controls", StringComparison.OrdinalIgnoreCase) => "/admin/controls",
            _ when string.Equals(tab, "status", StringComparison.OrdinalIgnoreCase) => "/admin/status",
            _ when string.Equals(tab, "password", StringComparison.OrdinalIgnoreCase) => "/admin/password",
            _ => null,
        };
        if (target is null)
            return null;

        var separator = '?';
        if (done is not null && Array.IndexOf(DoneCodes, done) >= 0)
        {
            target += separator + "done=" + done;
            separator = '&';
        }

        if (conn is not null && Enum.TryParse<MightPulseStatus>(conn, out var status) && Enum.IsDefined(status))
            target += separator + "conn=" + status.ToString();

        return target;
    }
}
