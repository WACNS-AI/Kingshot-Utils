using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Transfers.Controllers;

/// <summary>The visitor pages of the transfers feed (kingdom feeds spec §4). With the feed off there is no page.</summary>
[RequireFeature(TransferService.Feature)]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class TransfersController(
    TransferService transfers,
    BrowseOtherGate browse,
    IAccessService access,
    ISettings settings,
    ISiteSettingsService site
) : Controller
{
    private const string Departed = "out";

    [HttpGet("/kingdoms/{kid:int}/transfers")]
    public async Task<IActionResult> Kingdom(int kid, string? month, string? show, int? page, CancellationToken ct)
    {
        if (!settings.Current(TransferSettings.Enabled) || !IdParsing.TryParseKingdomId(kid.ToString(CultureInfo.InvariantCulture), out _))
            return NotFound();
        // Before the data: a blocked visitor must not cause a read.
        if (await browse.BlockedAsync(kid, ct) is { } gate)
            return this.GatePage(gate);
        if (await transfers.KingdomAsync(kid, month, wait: true, ct) is not { } vm)
            return NotFound();

        var departed = show == Departed;
        var rows = ListSlice.Page(departed ? vm.Out : vm.In, PageRequest.From(page, (await site.GetAsync(ct)).ListPageSize));
        // A page past the last one goes to the last page, so a stale link still lands on rows.
        if (rows.IsEmpty && rows.Total > 0 && rows.Page > 1)
            return Redirect(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"/kingdoms/{kid}/transfers?month={vm.Window.Month}&show={(departed ? Departed : "in")}&page={rows.Pages}"
                )
            );
        return View(new KingdomTransfersPageVm(vm, departed, rows, await access.CanAsync("player.lookup", ct)));
    }

    [HttpGet("/transfers")]
    public async Task<IActionResult> Newest(CancellationToken ct)
    {
        if (!settings.Current(TransferSettings.Enabled))
            return NotFound();
        return await transfers.NewestMonthAsync(ct) is { } month ? Redirect("/transfers/" + month) : View("Ranking", null);
    }

    [HttpGet("/transfers/{month}")]
    public async Task<IActionResult> Ranking(string month, string? group, int? page, CancellationToken ct)
    {
        int? number = null;
        if (!string.IsNullOrEmpty(group))
        {
            if (!int.TryParse(group, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
                return NotFound();
            number = parsed;
        }

        if (await transfers.RankingAsync(month, number, ct) is not { } vm)
            return NotFound();

        var rows = ListSlice.Page(vm.Rows, PageRequest.From(page, (await site.GetAsync(ct)).ListPageSize));
        if (rows.IsEmpty && rows.Total > 0 && rows.Page > 1)
        {
            var chosen = number is { } g ? string.Create(CultureInfo.InvariantCulture, $"group={g}&") : "";
            return Redirect(string.Create(CultureInfo.InvariantCulture, $"/transfers/{vm.Window.Month}?{chosen}page={rows.Pages}"));
        }
        return View("Ranking", new TransferRankingPageVm(vm, rows));
    }
}
