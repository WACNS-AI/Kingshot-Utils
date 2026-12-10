using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Schedule.Controllers;

/// <summary>
/// The schedule page (spec S7, C1): what is live, what is next and what is left today and this week, merged from the game's calendar, the
/// alliance's own events, Bear Hunts and KvK days. It reads stored data only; the one call to the game is the explicit "Load it now" button.
/// </summary>
[Route("schedule")]
[RequireFeature(ScheduleFeatures.View)]
public sealed class ScheduleController(
    SchedulePageService page,
    ScheduleFetchService fetch,
    BrowseOtherGate browse,
    CurrentVisitor visitor
) : Controller
{
    private static readonly IReadOnlyDictionary<ScheduleFetchOutcome, string> OutcomeCodes = new Dictionary<ScheduleFetchOutcome, string>
    {
        [ScheduleFetchOutcome.Loaded] = "loaded",
        [ScheduleFetchOutcome.Disabled] = "disabled",
        [ScheduleFetchOutcome.InvalidKingdom] = "invalid",
        [ScheduleFetchOutcome.TooFresh] = "fresh",
        [ScheduleFetchOutcome.CapReached] = "later",
        [ScheduleFetchOutcome.Unreachable] = "unreachable",
    };

    [HttpGet("")]
    public async Task<IActionResult> Index(string? kingdom, string? view, string? kinds, string? mine, string? fetched, CancellationToken ct)
    {
        var parsed = ParseKingdom(kingdom, out var invalid);
        if (parsed is { } kid && await browse.BlockedAsync(kid, ct) is { } gate)
            return this.GatePage(gate);

        var vm = await page.BuildAsync(new SchedulePageRequest(parsed, view, WithMine(kinds, mine)), ct);
        NoStoreWhenPersonal();
        ViewData["KingdomInvalid"] = invalid ? kingdom : null;
        ViewData["Fetched"] = fetched is { } code && OutcomeCodes.Values.Contains(code) ? code : null;
        return View(vm);
    }

    /// <summary>The list on its own: the page swaps it in every <c>schedule.page.refresh_seconds</c>.</summary>
    [HttpGet("fragment")]
    public async Task<IActionResult> Fragment(string? kingdom, string? view, string? kinds, string? mine, CancellationToken ct)
    {
        var parsed = ParseKingdom(kingdom, out _);
        if (parsed is { } kid && await browse.BlockedAsync(kid, ct) is not null)
            return NotFound();

        var vm = await page.BuildAsync(new SchedulePageRequest(parsed, view, WithMine(kinds, mine)), ct);
        Response.Headers.CacheControl = "private, no-store";
        return PartialView("~/Features/Schedule/Views/Schedule/_List.cshtml", vm);
    }

    /// <summary>"Load it now": one stored read of another kingdom's game calendar. Refused past the daily cap; the answer comes back as a notice on the page.</summary>
    [HttpPost("fetch")]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Fetch(string? kingdom, string? view, string? kinds, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Redirect("/signin?returnUrl=" + Uri.EscapeDataString(SchedulePageLogic.Url(ParseKingdom(kingdom, out _), SchedulePageLogic.ParseView(view, null), kinds)));

        var kid = ParseKingdom(kingdom, out _);
        if (kid is { } k && await browse.BlockedAsync(k, ct) is { } gate)
            return this.GatePage(gate);

        var outcome = await fetch.FetchAsync(kid, userId, ct);
        var target = SchedulePageLogic.Url(kid, SchedulePageLogic.ParseView(view, null), kinds) + "&fetched=" + OutcomeCodes[outcome];
        return Redirect(target);
    }

    private static int? ParseKingdom(string? value, out bool invalid)
    {
        invalid = false;
        if (string.IsNullOrWhiteSpace(value))
            return null;
        if (IdParsing.TryParseKingdomId(value, out var kid))
            return kid;
        invalid = true;
        return null;
    }

    /// <summary><c>mine=1</c> is the same as the "Mine" chip.</summary>
    private static string? WithMine(string? kinds, string? mine) =>
        mine == "1" ? string.IsNullOrWhiteSpace(kinds) ? SchedulePageLogic.ChipMine : kinds + "," + SchedulePageLogic.ChipMine : kinds;

    /// <summary>A signed-in visitor's page shows their own sign-ups, so no browser or proxy may keep it.</summary>
    private void NoStoreWhenPersonal()
    {
        if (visitor.UserId is not null)
            Response.Headers.CacheControl = "private, no-store";
    }
}
