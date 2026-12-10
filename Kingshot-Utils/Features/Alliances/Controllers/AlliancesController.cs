using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Alliances.Roster;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Alliances.Controllers;

[Route("alliances")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
[ListsPlayers(PrivacySurface.Roster)]
public sealed class AlliancesController(
    AllianceService alliances,
    IAccessService access,
    ISiteSettingsService settings,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    Kingshot_Utils.Features.Access.Preview.PreviewBuilder preview,
    Kingshot_Utils.Features.Insights.IInsightEngine insights,
    AllianceToolService tools,
    ISettings catalog,
    Microsoft.Extensions.Localization.IStringLocalizer<Kingshot_Utils.SharedResource> localizer
) : Controller
{
    [HttpGet("compare"), RequireFeature("alliance.compare")]
    public async Task<IActionResult> Compare(string? a, string? b, CancellationToken ct)
    {
        if (!TryParseSide(a, out var sideA) || !TryParseSide(b, out var sideB))
        {
            return Redirect(
                "/intel/compare?type=alliances&bad=1&a="
                    + Uri.EscapeDataString(a ?? "")
                    + "&b="
                    + Uri.EscapeDataString(b ?? "")
                    + "#compare-a"
            );
        }

        var page = await alliances.CompareAsync(sideA, sideB, ct);
        return View(new AllianceComparePageVm(a!.Trim(), b!.Trim(), page));
    }

    [HttpGet("{kid:int}/{tag}"), RequireFeature("alliance.lookup"), Previewable("alliance.lookup"), ServiceFilter(typeof(Kingshot_Utils.Features.Entry.RememberVisitFilter))]
    public async Task<IActionResult> Details(
        int kid,
        string tag,
        string? sort,
        string? dir,
        int? page,
        string? open,
        string? tab,
        string? chip,
        long? before,
        string? metric,
        int? range,
        CancellationToken ct
    )
    {
        if (
            !IdParsing.TryParseKingdomId(kid.ToString(System.Globalization.CultureInfo.InvariantCulture), out var kingdom)
            || !IdParsing.TryParseAllianceTag(tag, out var parsedTag)
        )
        {
            // Not a kingdom and tag the site can parse: the Intel page searches the text.
            return Redirect(
                "/intel?type=alliances&q="
                    + Uri.EscapeDataString(kid.ToString(System.Globalization.CultureInfo.InvariantCulture) + " " + tag)
            );
        }

        var data = await alliances.GetAsync(kingdom, parsedTag, ct);
        // A signed-out visitor at the preview level gets the header and the card, never the roster.
        if (Kingshot_Utils.Features.Access.Preview.PreviewMode.IsOn(HttpContext))
        {
            if (data.Model is not { } found)
                return View("~/Views/Shared/PreviewPage.cshtml", preview.AllianceNotStored(kingdom, parsedTag));
            // The best stored verdict lines for this alliance (stored data only; the engine makes no MightPulse call).
            var insight = await insights.AllianceAsync(kingdom, parsedTag, ct);
            var lines = await preview.VerdictsAsync(insight.Verdicts, access, ct);
            return View("~/Views/Shared/PreviewPage.cshtml", preview.Alliance(found, lines));
        }

        if (data.Status == MightPulseStatus.NotFound)
        {
            Response.StatusCode = StatusCodes.Status404NotFound;
        }

        var options = AllianceOptions.From(catalog);
        var query = RosterQuery.Parse(QueryValue, options);
        var removed = await privacy.OptedOutGovernorIdsAsync(ct);
        var pageVm = new AllianceDetailsPageVm(
            kingdom,
            parsedTag,
            data,
            await access.CanAsync("player.full-image", ct),
            removed,
            null,
            query.Sort,
            query.Descending,
            string.Equals(open, "history", StringComparison.Ordinal)
        )
        {
            Options = options,
            Query = query,
        };
        if (data.Model is not { } alliance)
            return View(pageVm);

        var who = new RosterAccess(
            await access.CanAsync("player.troops", ct),
            await access.CanAsync(HistoryFeatures.Quiet, ct),
            await access.CanAsync("insights.verdicts", ct)
        );
        query = query.Gated(who.TiersAllowed, who.QuietAllowed);
        var visibleTabs = new List<AllianceTabDef>();
        Kingshot_Utils.Features.Access.FeatureGate? tabGate = null;
        var activeTab = AllianceTabs.Parse(tab, open);
        foreach (var def in AllianceTabs.All)
        {
            var gate = def.GateKey is null ? new Kingshot_Utils.Features.Access.FeatureGate.Allowed() : await access.GateAsync(def.GateKey, ct);
            if (gate is Kingshot_Utils.Features.Access.FeatureGate.Hidden)
                continue;
            visibleTabs.Add(def);
            if (def.Key == activeTab && gate is not Kingshot_Utils.Features.Access.FeatureGate.Allowed)
                tabGate = gate;
        }

        if (visibleTabs.All(t => t.Key != activeTab))
            activeTab = AllianceTabs.Roster;
        var path = $"/alliances/{kingdom.ToString(System.Globalization.CultureInfo.InvariantCulture)}/{Uri.EscapeDataString(alliance.Tag)}";
        var tool = await tools.LoadAsync(alliance, who, ct);
        var vm = pageVm with
        {
            Sort = query.Sort,
            Descending = query.Descending,
            Query = query,
            Tab = activeTab,
            VisibleTabs = visibleTabs,
            Tool = tool,
            Access = who,
            ExportAllowed = await access.GateAsync("alliance.roster-export", ct) is not Kingshot_Utils.Features.Access.FeatureGate.Hidden,
            PickCompareAllowed = await access.GateAsync("player.compare", ct) is not Kingshot_Utils.Features.Access.FeatureGate.Hidden,
            TabGate = tabGate,
        };

        if (activeTab == AllianceTabs.Roster)
        {
            var siteSettings = await settings.GetAsync(ct);
            // A removed member keeps its place in the order, but its name must not decide where it sits.
            var shown = await privacy.FilterAsync(tool.Roster, m => PlayerRef.OfGovernor(m.GovernorId), PrivacySurface.Roster, ct);
            var roster = shown.Select(m => removed.Contains(m.GovernorId) ? m with { NickName = null } : m).ToList();
            var view = RosterTool.Run(roster, query);
            // A roster up to the show-all limit is one page with every member; a larger one is paged.
            var request = RosterPaging.RequestFor(roster.Count, siteSettings.RosterShowAllMax, page, options.RosterPageSize);
            request = (request with { Size = Math.Max(request.Size, 1) }).ClampTo(view.Sorted.Count);
            if (page is { } asked && asked > request.Page && view.Sorted.Count > 0)
            {
                // A page past the last one goes to the last page, keeping the sort and filters, so a stale link still lands on rows.
                return Redirect(path + query.QueryString(query.HasCustomSort, ("page", request.Page.ToString(System.Globalization.CultureInfo.InvariantCulture))));
            }

            var items = view.Sorted.Skip(request.Offset).Take(request.Size).ToList();
            var members = Kingshot_Utils.Paging.Paged<AllianceMemberVm>.Of(items, view.Sorted.Count, request);
            var visibleRoster = roster.Where(m => !removed.Contains(m.GovernorId)).ToList();
            var summaryLink = Kingshot_Utils.Features.ShareCards.ShareLinks.Absolute(
                path + query.QueryString(query.HasCustomSort),
                Request.Scheme,
                Request.Host.ToString(),
                Request.PathBase.ToString()
            );
            vm = vm with { Members = members, RosterView = view };
            vm = vm with
            {
                SummaryText = RosterSummary.Build(
                    localizer,
                    alliance,
                    visibleRoster,
                    alliance.Roster.Count > 0 ? alliance.Roster.Count : alliance.MemberCount ?? 0,
                    options.SummaryTopMembers,
                    who.QuietAllowed ? tool.QuietCount : null,
                    summaryLink
                ),
            };
        }
        else if (tabGate is null)
        {
            switch (activeTab)
            {
                case AllianceTabs.Quiet:
                    vm = vm with { QuietTab = await tools.QuietTabAsync(alliance, ct) };
                    break;
                case AllianceTabs.Growth:
                    vm = vm with { GrowthTab = await tools.GrowthTabAsync(alliance, ct) };
                    break;
                case AllianceTabs.Changes:
                    vm = vm with { ChangesTab = await tools.ChangesTabAsync(alliance, path, AllianceToolService.ChipOf(chip), before, ct) };
                    break;
                case AllianceTabs.History:
                    vm = vm with { HistoryTab = await tools.HistoryTabAsync(alliance, path, metric, range, ct) };
                    break;
            }
        }

        return View(vm);
    }

    /// <summary>
    /// The roster as a CSV file, in the order and with the filters of the page (<c>sort</c>, <c>dir</c> and the filter parameters are the same).
    /// Opted-out members are dropped; shield, burn and location are never in it.
    /// </summary>
    [HttpGet("{kid:int}/{tag}/roster.csv"), RequireFeature("alliance.lookup"), RequireFeature("alliance.roster-export")]
    public async Task<IActionResult> RosterCsvFile(int kid, string tag, CancellationToken ct)
    {
        if (
            !IdParsing.TryParseKingdomId(kid.ToString(System.Globalization.CultureInfo.InvariantCulture), out var kingdom)
            || !IdParsing.TryParseAllianceTag(tag, out var parsedTag)
        )
        {
            return NotFound();
        }

        var data = await alliances.GetAsync(kingdom, parsedTag, ct);
        if (data.Model is not { } alliance || alliance.Roster.Count == 0)
            return NotFound();
        var options = AllianceOptions.From(catalog);
        var who = new RosterAccess(await access.CanAsync("player.troops", ct), await access.CanAsync(HistoryFeatures.Quiet, ct), false);
        var query = RosterQuery.Parse(QueryValue, options).Gated(who.TiersAllowed, who.QuietAllowed);
        var tool = await tools.LoadAsync(alliance, who, ct);
        var rows = await privacy.FilterAsync(tool.Roster, m => PlayerRef.OfGovernor(m.GovernorId), PrivacySurface.Export, ct);
        var removed = await privacy.OptedOutGovernorIdsAsync(ct);
        var view = RosterTool.Run(rows.Where(m => !removed.Contains(m.GovernorId)).ToList(), query);
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(System.Text.Encoding.UTF8.GetBytes(RosterCsv.Build(view.Sorted, who.TiersAllowed)), "text/csv; charset=utf-8", RosterCsv.FileName(alliance.Kid, alliance.Tag));
    }

    /// <summary>A query value; a parameter given more than once (the rank chips) is joined with commas.</summary>
    private string? QueryValue(string key) => Request.Query.TryGetValue(key, out var v) && v.Count > 0 ? string.Join(',', v.ToArray()) : null;

    /// <summary>"1241:ABC": kingdom id, a colon, then the tag (which may itself contain colons).</summary>
    private static bool TryParseSide(string? input, out (int kid, string tag) side)
    {
        side = default;
        var colon = input?.IndexOf(':') ?? -1;
        if (
            colon < 0
            || !IdParsing.TryParseKingdomId(input![..colon], out var kid)
            || !IdParsing.TryParseAllianceTag(input[(colon + 1)..], out var tag)
        )
        {
            return false;
        }

        side = (kid, tag);
        return true;
    }
}
