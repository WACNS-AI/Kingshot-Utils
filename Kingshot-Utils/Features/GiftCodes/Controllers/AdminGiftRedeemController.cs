using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.GiftCodes.Controllers;

/// <summary>
/// The Queue page of the staff-only auto-redeem area: run state and pause, progress per code, registered IDs, bulk registration
/// of an alliance roster and the scheduled roster sync. The proxies, connections and limits have their own pages
/// (<see cref="AdminRedeemProxiesController"/>, <see cref="AdminRedeemExitsController"/>, <see cref="AdminRedeemLimitsController"/>).
/// Every POST is audited by the global audit filter.
/// </summary>
[Route("admin/gift-redeem")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminGiftRedeemController(
    GiftRedeemService redeem,
    GiftCodePlayers players,
    GiftCodeRosterSync sync,
    IRedeemExits exits,
    ISiteSettingsService settings,
    TimeProvider time
) : Controller
{
    public const int MaxSyncAlliances = 20;

    private static readonly char[] IdSeparators = [',', ';', ' ', '\n', '\r', '\t'];

    [HttpGet("")]
    public async Task<IActionResult> Index(
        string? done,
        string? error,
        string? n,
        string? k,
        string? x,
        string? pq,
        string? ps,
        string? psrc,
        string? before,
        string? after,
        CancellationToken ct
    )
    {
        // The proxy list used to live on this page: an old address with its filters, page or result codes goes to the Proxies page.
        var proxyQuery = Request.Query.Where(q => q.Key is "xq" or "xs" or "xt" or "xp").ToList();
        if (
            proxyQuery.Count > 0
            || RedeemAdminPages.ProxyDoneCodes.Contains(done)
            || RedeemAdminPages.ProxyErrorCodes.Contains(error)
        )
        {
            var keep = Request.Query.Where(q => q.Key is "xq" or "xs" or "xt" or "xp" or "done" or "error" or "n").ToList();
            var query = string.Join("&", keep.Select(q => Uri.EscapeDataString(q.Key) + "=" + Uri.EscapeDataString(q.Value.ToString())));
            return Redirect(RedeemAdminPages.Proxies + (query.Length > 0 ? "?" + query : ""));
        }

        var s = await settings.GetAsync(ct);
        var state = await redeem.StateAsync(ct);
        var (total, paused) = await players.CountsAsync(ct);
        var playerFilter = PlayerListFilter.From(pq, ps, psrc);
        var playerPage = await players.SearchAsync(
            playerFilter.Q,
            playerFilter.Paused,
            playerFilter.Source,
            KeysetRequest.From(before, after, s.AdminListPageSize, numericId: false),
            ct
        );
        return View(
            new AdminGiftRedeemPageModel(
                s,
                state,
                state.IsPaused(time.GetUtcNow().UtcDateTime),
                await redeem.ProgressAsync(ct),
                await redeem.PendingWorkAsync(ct),
                total,
                paused,
                playerPage.Items,
                RedeemAdminPages.Notices(done, error, n, k, x),
                playerFilter,
                playerPage.Total,
                RedeemEstimate.CallsPerMinute(exits.ReadyCount(s), s.GiftRedeemPerMinute, RedeemLimits.Parallel(s), exits.AverageCallSeconds()),
                playerPage
            )
        );
    }

    [HttpGet("code/{codeId:long}/claims")]
    public async Task<IActionResult> Claims(long codeId, string? status, string? before, string? after, CancellationToken ct)
    {
        if (codeId <= 0 || status is not ("success" or "already"))
            return BadRequest();
        var progress = await redeem.ProgressForCodeAsync(codeId, ct);
        if (progress is null)
            return NotFound();
        var size = (await settings.GetAsync(ct)).AdminListPageSize;
        var playersForCode = await redeem.ClaimedPlayersAsync(codeId, status, KeysetRequest.From(before, after, size, numericId: false), ct);
        return View("CodeClaims", new CodeClaimsPageModel(progress, status, playersForCode));
    }

    [HttpPost("pause")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Pause(CancellationToken ct)
    {
        await redeem.PauseAsync(GiftRedeemService.PauseOwner, null, ct);
        return Redirect("/admin/gift-redeem?done=paused");
    }

    [HttpPost("resume")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Resume(CancellationToken ct)
    {
        await redeem.ResumeAsync(ct);
        return Redirect("/admin/gift-redeem?done=resumed");
    }

    [HttpPost("players/{governorId}/{change}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePlayer(string governorId, string change, CancellationToken ct)
    {
        if (!IdParsing.TryParseGovernorId(governorId, out var gid))
            return Redirect("/admin/gift-redeem?error=missing");
        switch (change)
        {
            case "pause":
                return Done(await players.SetPausedAsync(gid, true, ct), "player-paused");
            case "resume":
                var ok = await players.SetPausedAsync(gid, false, ct);
                if (ok)
                    await redeem.EnqueuePlayerAsync(gid, ct);
                return Done(ok, "player-resumed");
            case "remove":
                return Done(await players.RemoveAsync(gid, ct), "player-removed");
            default:
                return NotFound();
        }
    }

    /// <summary>
    /// Adds players by governor ID (one per line, or separated by commas or spaces), whoever they are: they need not be
    /// in a registered roster, the home kingdom or an alliance.
    /// </summary>
    [HttpPost("players/add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddPlayers([FromForm] string? ids, CancellationToken ct)
    {
        var list = (ids ?? "").Split(IdSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (list.Length == 0)
            return Redirect("/admin/gift-redeem?error=players-missing");
        if (list.Length > GiftCodePlayers.MaxOwnerIds)
            return Redirect("/admin/gift-redeem?error=players-too-many");
        var r = await players.RegisterByOwnerAsync(list, ct);
        return Redirect(
            string.Create(CultureInfo.InvariantCulture, $"/admin/gift-redeem?done=players-added&n={r.Added}&k={r.Known}&x={r.Skipped}")
        );
    }

    /// <summary>Registers every member of one alliance now.</summary>
    [HttpPost("roster")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Roster([FromForm] string? kid, [FromForm] string? tag, CancellationToken ct)
    {
        if (!TryAlliance(kid, tag, out var k, out var t))
            return Redirect("/admin/gift-redeem?error=alliance-invalid");
        var result = await players.RegisterRosterAsync(k, t, GiftCodePlayers.SourceOwner, CallPriority.Interactive, ct: ct);
        return Redirect(
            result.Status == MightPulseStatus.Ok
                ? $"/admin/gift-redeem?done=roster&n={result.Added}"
                : "/admin/gift-redeem?error=roster-failed"
        );
    }

    [HttpPost("sync")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSync([FromForm] string? kid, [FromForm] string? tag, CancellationToken ct)
    {
        if (!TryAlliance(kid, tag, out var k, out var t))
            return Redirect("/admin/gift-redeem?error=alliance-invalid");
        var s = await settings.GetAsync(ct);
        var entry = GiftCodeRosterSync.Format(k, t);
        if (
            !s.GiftRedeemSyncAlliances.Contains(entry, StringComparer.OrdinalIgnoreCase)
            && s.GiftRedeemSyncAlliances.Count < MaxSyncAlliances
        )
            await settings.SaveAsync(s with { GiftRedeemSyncAlliances = [.. s.GiftRedeemSyncAlliances, entry] }, ct);
        return Redirect("/admin/gift-redeem?done=sync-added");
    }

    [HttpPost("sync/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveSync([FromForm] string? entry, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var left = s.GiftRedeemSyncAlliances.Where(a => !string.Equals(a, entry, StringComparison.OrdinalIgnoreCase)).ToList();
        if (left.Count == s.GiftRedeemSyncAlliances.Count)
            return Redirect("/admin/gift-redeem?error=missing");
        await settings.SaveAsync(s with { GiftRedeemSyncAlliances = left }, ct);
        return Redirect("/admin/gift-redeem?done=sync-removed");
    }

    [HttpPost("sync/run")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RunSync(CancellationToken ct)
    {
        var totals = await sync.SyncNowAsync(await settings.GetAsync(ct), CallPriority.Interactive, ct);
        return Redirect(string.Create(CultureInfo.InvariantCulture, $"/admin/gift-redeem?done=synced&n={totals.Added}&k={totals.Left}"));
    }

    private static bool TryAlliance(string? kid, string? tag, out int k, out string t)
    {
        t = tag?.Trim() ?? "";
        return IdParsing.TryParseKingdomId(kid, out k) && t.Length is > 0 and <= IdParsing.AllianceTagMaxLength && !t.Contains('/');
    }

    private RedirectResult Done(bool ok, string done) =>
        Redirect(ok ? "/admin/gift-redeem?done=" + done : "/admin/gift-redeem?error=missing");
}
