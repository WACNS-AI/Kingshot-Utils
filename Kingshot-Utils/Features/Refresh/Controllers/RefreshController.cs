using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.Settings;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Features.SitePages;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Refresh.Controllers;

/// <summary>
/// The refresh button's endpoint. Open to guests (unless the whole site is behind sign-in) because <see cref="RefreshService"/>
/// makes the permission decision (the "Refresh data" feature, the plan's limits). Always answers with a 303 to a local page,
/// with the outcome in <c>?refreshed=</c>. The refresh runs in the visitor lane: a refresh that does not finish within the page's wait
/// is answered <c>pending</c> and the page it goes back to fills itself in when the data is ready.
/// </summary>
[ListsPlayers(PrivacySurface.Profile)]
public sealed class RefreshController(
    RefreshService refresh,
    ResilientMightPulseClient fetches,
    IAccessService access,
    BrowseOtherGate browse,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    CurrentVisitor visitor,
    GovernorLinkStore links,
    HomeKingdomResolver homes,
    StoredResourceStore stored,
    ISettings settings
) : Controller
{
    public const string QueryKey = "refreshed";

    /// <summary>TempData entry holding the resource key of a refresh that is still running, read once by the page the visitor is sent back to.</summary>
    public const string StillUpdatingKey = "RefreshStillUpdating";

    [HttpPost("refresh")]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Refresh([FromForm] string? resourceKey, [FromForm] string? returnUrl, CancellationToken ct)
    {
        if (!MightPulseResource.TryParse(resourceKey, out var resource) || resource is null)
            return BadRequest();
        // A Transient answer is kept nowhere, so refreshing it would only spend a request: no page offers it.
        if (resource.Transient)
            return BadRequest();

        var back = string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl;
        if (!Url.IsLocalUrl(back))
            return BadRequest();

        // The refresh runs in the visitor lane; this request waits only within the page's budget, so it has the ordinary deadline.
        var result = await refresh.RefreshThroughLaneAsync(resource, ct);
        // A refresh still running when the wait ended: the page we send them back to polls this key and fills itself in.
        if (result.StillRunning)
            TempData[StillUpdatingKey] = resource.Key;
        Response.Headers.Location = WithFlag(back, Flag(result));
        return StatusCode(StatusCodes.Status303SeeOther);
    }

    /// <summary>
    /// Where a page's fetch stands, for the "fetching" notice's poller: <c>{"state":"pending"|"ready"|"notfound"|"unavailable"}</c>.
    /// It never starts a fetch and never calls out; it reads the lane, the memory copy, the stored copy and the negative cache.
    /// Only for a key the caller could already open a page for: the site-wide sign-in rule applies as to any endpoint, and a
    /// resource the visitor's feature or kingdom-browsing gates keep out of reach answers 404 like the page does for a hidden feature.
    /// </summary>
    [HttpGet("refresh/status")]
    [EnableRateLimiting(LiveApiRateLimiting.StatusPolicyName)]
    public async Task<IActionResult> Status([FromQuery] string? resourceKey, CancellationToken ct)
    {
        Response.Headers.CacheControl = "no-store";
        if (!MightPulseResource.TryParse(resourceKey, out var resource) || resource is null)
            return BadRequest();
        if (!await MayViewAsync(resource, ct))
            return NotFound();

        var state = await fetches.StateOfAsync(resource.Key, ct);
        return Json(new { state = state.ToString().ToLowerInvariant() });
    }

    /// <summary>
    /// Whether a page the caller may open can be waiting on <paramref name="resource"/>, with the gates that page applies, so the
    /// status of a key is not a way round them and not a way to probe stored keys. Only the kinds of key a page fetches through
    /// the visitor lane are accepted; every other kind, and any key the caller may not view, answers the same (not allowed).
    /// </summary>
    private async Task<bool> MayViewAsync(MightPulseResource resource, CancellationToken ct)
    {
        async Task<bool> AnyAsync(params string[] features)
        {
            foreach (var feature in features)
            {
                if (await access.CanAsync(feature, ct))
                    return true;
            }

            return false;
        }

        async Task<bool> BrowseAsync(int kid) => await browse.BlockedAsync(kid, ct) is null;

        return resource switch
        {
            // The profile page (players/{id}, governor ids only) needs player.lookup and refuses a removed player; the Home page
            // also shows the signed-in visitor's own linked player without that feature.
            PlayerResource { IdType: PlayerIdType.GovernorId } p => !await privacy.IsOptedOutAsync(p.Id, p.Id, ct)
                && (await access.CanAsync("player.lookup", ct) || await IsOwnLinkedPlayerAsync(p.Id, ct)),
            // The compare page needs player.compare and never fetches a batch that holds a removed player (it filters them out).
            PlayersBatchResource b => await access.CanAsync("player.compare", ct) && !await AnyRemovedAsync(b.Ids, ct),
            // The Home page's cards show the visitor's home alliance, kingdom, KvK and events without these features (see IsHomeCardAsync).
            AllianceResource => await AnyAsync("alliance.lookup", "alliance.compare") || await IsHomeCardAsync(resource, ct),
            // The KvK page of the visitor's home kingdom (always open to them) also shows its opponent's kingdom in the head-to-head.
            KingdomResource k => await BrowseAsync(k.Kid) || await IsHomeCardAsync(resource, ct) || await IsHomeOpponentAsync(k.Kid, ct),
            RanksResource r => await BrowseAsync(r.Kid),
            EventsResource e => await BrowseAsync(e.Kid) || await IsHomeCardAsync(resource, ct),
            KvkResource k => await BrowseAsync(k.Kid) || await IsHomeCardAsync(resource, ct),
            // The scores are shown only on the kingdom's KvK page (the browse rule); the matchups list has no scores.
            KvkScoresResource k => await BrowseAsync(k.Kid),
            KvkMatchupsResource => await access.CanAsync("kvk.matchups", ct),
            KingdomsPageResource => true, // the kingdom list pages have no gate of their own
            // The transfers pages: the feed's switch, their feature and the browse rule. The job's own transfer keys are no page's.
            KingdomTransfersResource k => settings.Current(TransferSettings.Enabled)
                && await access.CanAsync(TransferService.Feature, ct)
                && await BrowseAsync(k.Kid),
            _ => false, // a key no page fetches through the lane (a uid player, the crawler's roster copy, anything new)
        };
    }

    /// <summary>
    /// Whether <paramref name="resource"/> is one of the cards the Home page shows this visitor for their own home: the home
    /// alliance (only when a home alliance tag is set, as Home shows the card), the home kingdom, its KvK and its events. Home
    /// shows these with no feature check, so a card still fetching must be pollable; any other alliance or kingdom is not covered.
    /// </summary>
    private async Task<bool> IsHomeCardAsync(MightPulseResource resource, CancellationToken ct)
    {
        HomeChoice? home;
        try
        {
            home = await homes.ResolveAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false; // the page itself fails when the home cannot be read; nothing to vouch for here
        }

        return home is not null
            && resource switch
            {
                AllianceResource a => home.Tag is { } tag && a.Kid == home.Kid && string.Equals(a.Tag, tag, StringComparison.OrdinalIgnoreCase),
                KingdomResource k => k.Kid == home.Kid,
                EventsResource e => e.Kid == home.Kid,
                KvkResource k => k.Kid == home.Kid,
                _ => false,
            };
    }

    /// <summary>
    /// Whether <paramref name="kid"/> is the opponent the visitor's home kingdom's stored matchup names: the kingdom the head-to-head
    /// on the home kingdom's KvK page (which this visitor may always open) waits for. Decided from the stored matchup alone, never
    /// by calling out; no stored matchup, a bye, or an unreadable copy means no.
    /// </summary>
    private async Task<bool> IsHomeOpponentAsync(int kid, CancellationToken ct)
    {
        try
        {
            if (await homes.ResolveAsync(ct) is not { } home || !await BrowseOwnAsync(home.Kid, ct))
                return false;
            if (await stored.GetAsync(new KvkResource(home.Kid).Key, ct) is not { Status: MightPulseStatus.Ok } copy)
                return false;
            var matchup = System.Text.Json.JsonSerializer.Deserialize<MightPulse.Dtos.KvkDto>(copy.Json, MightPulseJson.Options);
            return matchup is { Bye: not true, Opponent.Kid: > 0 and var opponent } && opponent == kid;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return false; // an unreadable copy or store: not vouched for
        }
    }

    private async Task<bool> BrowseOwnAsync(int kid, CancellationToken ct) => await browse.BlockedAsync(kid, ct) is null;

    private async Task<bool> IsOwnLinkedPlayerAsync(string governorId, CancellationToken ct) =>
        visitor.UserId is { } userId && await links.GetAsync(userId, ct) is { } link && link.GovernorId == governorId;

    private async Task<bool> AnyRemovedAsync(IReadOnlyList<string> ids, CancellationToken ct)
    {
        foreach (var id in ids)
        {
            if (await privacy.IsOptedOutAsync(id, id, ct))
                return true;
        }

        return false;
    }

    public static string Flag(RefreshResult r) =>
        r.Outcome is RefreshService.ApiPending or RefreshService.NotFound ? r.Outcome
        : r.Decision.Allowed ? "1"
        : r.Decision.Reason switch
        {
            RefreshBlock.TooSoon => "wait",
            RefreshBlock.HourlyCapReached => "cap",
            RefreshBlock.NoApiKeyAvailable => "nokey",
            _ => "denied",
        };

    /// <summary>Adds <c>refreshed=flag</c> to a local URL, replacing an earlier one and keeping any fragment.</summary>
    private static string WithFlag(string url, string flag)
    {
        var hash = url.IndexOf('#');
        var fragment = hash >= 0 ? url[hash..] : "";
        var rest = hash >= 0 ? url[..hash] : url;
        var q = rest.IndexOf('?');
        var path = q >= 0 ? rest[..q] : rest;
        var pairs = q >= 0 ? rest[(q + 1)..].Split('&', StringSplitOptions.RemoveEmptyEntries) : [];
        var kept = pairs.Where(p => !p.StartsWith(QueryKey + "=", StringComparison.Ordinal) && p != QueryKey).ToList();
        kept.Add(QueryKey + "=" + flag);
        return path + "?" + string.Join('&', kept) + fragment;
    }
}
