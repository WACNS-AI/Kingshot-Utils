using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Entry;

/// <summary>Where the default kingdom for this visit came from.</summary>
public enum EntrySource
{
    /// <summary>The signed-in player chose it on their account.</summary>
    Personal,

    /// <summary>The player's claimed governor lives there (reserved for the account work that links governors).</summary>
    Linked,

    /// <summary>This device viewed it last (the <c>kc_last</c> cookie).</summary>
    Remembered,

    /// <summary>The site's own home kingdom, set in admin.</summary>
    Site,
}

public sealed record EntryKingdom(int Kid, EntrySource Source);

public sealed record EntryAlliance(int Kid, string Tag, EntrySource Source);

/// <summary>
/// The one answer to "which kingdom and alliance does this visitor mean by default?". Entry pages (<c>/kvk</c>, <c>/kingdoms</c>,
/// <c>/alliance</c>, the header chip) read it so no page opens on an empty number box.
/// </summary>
public interface IEntryContext
{
    Task<EntryKingdom?> KingdomAsync(CancellationToken ct);
    Task<EntryAlliance?> AllianceAsync(CancellationToken ct);
    void Remember(HttpContext http, int kid, (int Kid, string Tag)? alliance);

    /// <summary>Deletes <c>kc_last</c>.</summary>
    void Forget(HttpContext http);
}

/// <summary>
/// Order: the player's own home, then what this device viewed last (while <see cref="SiteSettings.RecallEnabled"/>), then the
/// site's home. Remember writes <c>kc_last</c>; bots never get it.
/// </summary>
public sealed class EntryContext(
    IHttpContextAccessor accessor,
    HomeKingdomResolver homes,
    ISiteSettingsService settings,
    Kingshot_Utils.Features.Access.BrowseOtherGate browse,
    Kingshot_Utils.Features.Access.IAccessService access
) : IEntryContext
{
    private Task<EntryKingdom?>? _kingdom;
    private Task<EntryAlliance?>? _alliance;

    public Task<EntryKingdom?> KingdomAsync(CancellationToken ct) => _kingdom ??= KingdomCoreAsync(ct);

    public Task<EntryAlliance?> AllianceAsync(CancellationToken ct) => _alliance ??= AllianceCoreAsync(ct);

    private async Task<EntryKingdom?> KingdomCoreAsync(CancellationToken ct)
    {
        if (await homes.PersonalAsync(ct) is { } mine)
            return new EntryKingdom(mine.Kid, EntrySource.Personal);

        var s = await settings.GetAsync(ct);
        // A remembered kingdom the visitor may not browse (the "other kingdoms" gate) is dropped, so the site's home answers instead.
        if (s.RecallEnabled && ReadCookie() is { } last && await browse.BlockedAsync(last.Kid, ct) is null)
            return new EntryKingdom(last.Kid, EntrySource.Remembered);

        return s.HomeKingdomId is > 0 and var site ? new EntryKingdom(site, EntrySource.Site) : null;
    }

    private async Task<EntryAlliance?> AllianceCoreAsync(CancellationToken ct)
    {
        if (await homes.PersonalAsync(ct) is { } mine)
            return mine.Tag is { } t && IdParsing.TryParseAllianceTag(t, out var tag) ? new EntryAlliance(mine.Kid, tag, EntrySource.Personal) : null;

        var s = await settings.GetAsync(ct);
        // A remembered alliance opens only where the alliance page itself would: the lookup allowed and its kingdom not blocked.
        if (s.RecallEnabled && ReadCookie() is { } last)
        {
            // This device viewed a kingdom with no alliance: nothing to open (the site's alliance is not its).
            if (last.AllianceKid is not { } ak || last.Tag is not { } lt)
                return null;
            if (await access.CanAsync("alliance.lookup", ct) && await browse.BlockedAsync(ak, ct) is null)
                return new EntryAlliance(ak, lt, EntrySource.Remembered);
        }

        return s.HomeKingdomId is > 0 and var site && IdParsing.TryParseAllianceTag(s.HomeAllianceTag, out var siteTag)
            ? new EntryAlliance(site, siteTag, EntrySource.Site)
            : null;
    }

    private KcLast? ReadCookie() =>
        accessor.HttpContext?.Request.Cookies.TryGetValue(KcLastCookie.Name, out var value) == true ? KcLastCookie.Parse(value) : null;

    public void Remember(HttpContext http, int kid, (int Kid, string Tag)? alliance)
    {
        // The filter reads the settings first, so a cached copy is there; without one, the defaults apply.
        var s = settings.Peek() ?? new SiteSettings();
        if (!s.RecallEnabled || kid <= 0 || EntryBots.IsBot(http))
            return;
        // A page that only knows the kingdom keeps the alliance already remembered; a new alliance replaces it, Forget clears it.
        if (alliance is null && KcLastCookie.Parse(http.Request.Cookies[KcLastCookie.Name]) is { AllianceKid: { } ak, Tag: { } tag })
            alliance = (ak, tag);
        http.Response.Cookies.Append(KcLastCookie.Name, KcLastCookie.Format(kid, alliance), Options(http, s.RecallDays));
    }

    public void Forget(HttpContext http) => http.Response.Cookies.Delete(KcLastCookie.Name, Options(http, 0));

    private static CookieOptions Options(HttpContext http, int days) =>
        new()
        {
            HttpOnly = true,
            Secure = http.Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
            IsEssential = true,
            MaxAge = days > 0 ? TimeSpan.FromDays(days) : null,
        };
}

/// <summary>A request whose user agent names a bot or script. An empty user agent is not treated as a bot.</summary>
public static class EntryBots
{
    public static bool IsBot(HttpContext http) =>
        http.Request.Headers.UserAgent.ToString() is { Length: > 0 } ua && Kingshot_Utils.Traffic.UserAgentInfo.Parse(ua).IsBot;
}

/// <summary>What the "This device" block says is remembered, and where Forget returns to.</summary>
public sealed record ForgetDeviceVm(int Kid, string? Tag, string ReturnUrl);
