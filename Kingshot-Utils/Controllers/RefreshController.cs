using Kingshot_Utils.Access;
using Kingshot_Utils.MightPulse.Storage;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

/// <summary>
/// The refresh button's endpoint. Open to guests (unless the whole site is behind sign-in) because <see cref="RefreshService"/>
/// makes the permission decision (the "Refresh data" feature, the plan's limits). Always answers with a 303 to a local page,
/// with the outcome in <c>?refreshed=</c>.
/// </summary>
public sealed class RefreshController(RefreshService refresh) : Controller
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
