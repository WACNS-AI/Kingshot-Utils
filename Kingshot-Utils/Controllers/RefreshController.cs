using Kingshot_Utils.Access;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

/// <summary>
/// The refresh button's endpoint. Open to guests (unless the whole site is behind sign-in) because <see cref="RefreshService"/>
/// makes the permission decision (the "Refresh data" feature, the plan's limits). Always answers with a 303 to a local page,
/// with the outcome in <c>?refreshed=</c>.
/// </summary>
public sealed class RefreshController(RefreshService refresh, ResilientMightPulseClient fetches, IAccessService access, BrowseOtherGate browse)
    : Controller
{
    public const string QueryKey = "refreshed";

    [HttpPost("refresh")]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [ValidateAntiForgeryToken]
    [Diagnostics.RequestDeadline(Diagnostics.DeadlineKind.Long)] // waits up to 60 s for the game API; the attribute goes away when refresh moves off the request (a later stage)
    public async Task<IActionResult> Refresh([FromForm] string? resourceKey, [FromForm] string? returnUrl, CancellationToken ct)
    {
        if (!MightPulseResource.TryParse(resourceKey, out var resource) || resource is null)
            return BadRequest();

        var back = string.IsNullOrEmpty(returnUrl) ? "/" : returnUrl;
        if (!Url.IsLocalUrl(back))
            return BadRequest();

        var result = await refresh.RefreshWithOutcomeAsync(resource, ct);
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

    /// <summary>The gates the pages showing <paramref name="resource"/> apply, so the status of a resource is not a way round them.</summary>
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
            PlayerResource or PlayersBatchResource => await AnyAsync("player.lookup", "player.compare"),
            AllianceResource => await AnyAsync("alliance.lookup", "alliance.compare"),
            AllianceMembersResource => await AnyAsync("alliance.lookup"),
            KingdomResource k => await BrowseAsync(k.Kid),
            RanksResource r => await BrowseAsync(r.Kid),
            EventsResource e => await BrowseAsync(e.Kid),
            KvkResource k => await BrowseAsync(k.Kid),
            KvkScoresResource k => await BrowseAsync(k.Kid) || await AnyAsync("kvk.matchups"),
            KvkMatchupsResource => await AnyAsync("kvk.matchups"),
            _ => true, // the kingdom list pages have no gate of their own
        };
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
