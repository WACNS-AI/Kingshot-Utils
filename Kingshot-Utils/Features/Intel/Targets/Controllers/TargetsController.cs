using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Intel.Targets.Controllers;

/// <summary>
/// My targets (spec S4 §4.7): the signed-in user's own list of players, alliances and kingdoms. Every change is a POST with an antiforgery token,
/// per-user limited, and takes the user from the session, never from the form. A signed-out visitor is sent to sign in and back.
/// </summary>
[Route("intel/targets")]
[Authorize(AuthenticationSchemes = AuthSchemes.User)]
[RequireFeature(MyTargets.FeatureKey)]
public sealed class TargetsController(TargetsService targets, MyTargets mine, IMeAccessor me) : Controller
{
    private static readonly Dictionary<TargetChange, string> Codes = new()
    {
        [TargetChange.Done] = "saved",
        [TargetChange.NotFound] = "missing",
        [TargetChange.RateLimited] = "slow",
        [TargetChange.Invalid] = "invalid",
        [TargetChange.GroupLimit] = "groups",
        [TargetChange.NameTaken] = "taken",
    };

    [HttpGet("")]
    public async Task<IActionResult> Index(string? sort, string? kind, long? group, int? page, string? done, CancellationToken ct)
    {
        if (await UserIdAsync(ct) is not { } userId)
            return LocalRedirect("/signin?returnUrl=" + Uri.EscapeDataString("/intel/targets"));
        var query = new TargetsQuery(TargetSorts.Normalise(sort), TargetKeys.ParseKind(kind), group is { } g && g >= 0 ? g : null, Math.Max(1, page ?? 1));
        return View(await targets.PageAsync(userId, query, done, ct));
    }

    /// <summary>Track one target (the Track button and the search row action).</summary>
    [HttpPost("add")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add(string? kind, string? key, string? note, long? groupId, string? newGroupName, string? returnUrl, CancellationToken ct)
    {
        if (TargetKeys.ParseKind(kind) is not { } k)
            return BadRequest();
        var result = await mine.AddAsync(new TargetRequest(k, key ?? "", note, groupId, newGroupName), ct);
        return result.Outcome switch
        {
            TargetOutcome.NotSignedIn => LocalRedirect("/signin?returnUrl=" + Uri.EscapeDataString(Back(returnUrl))),
            TargetOutcome.Added or TargetOutcome.AlreadyTracked => LocalRedirect(Back(returnUrl)),
            TargetOutcome.CapReached => LocalRedirect("/intel/targets?done=cap"),
            TargetOutcome.RateLimited => LocalRedirect("/intel/targets?done=slow"),
            TargetOutcome.OptedOut => LocalRedirect("/intel/targets?done=hidden"),
            _ => BadRequest(),
        };
    }

    /// <summary>"Track selected" from a roster or a result list: many keys of one kind in one post.</summary>
    [HttpPost("add-many")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddMany(string? kind, string[]? keys, string? returnUrl, CancellationToken ct)
    {
        if (TargetKeys.ParseKind(kind) is not { } k)
            return BadRequest();
        var result = await mine.AddManyAsync(k, keys ?? [], ct);
        if (result is null)
            return LocalRedirect("/intel/targets?done=slow");
        var inv = CultureInfo.InvariantCulture;
        return LocalRedirect(
            "/intel/targets?done=many&added=" + result.Added.ToString(inv) + "&already=" + result.AlreadyTracked.ToString(inv) + "&notfit=" + result.NotFit.ToString(inv)
        );
    }

    [HttpPost("edit")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(long id, string? note, long? groupId, string? newGroupName, bool alert, string? returnUrl, bool alertRules, string? alertPct, int[]? alertKinds, CancellationToken ct) =>
        await Changed(userId => targets.EditAsync(userId, id, note, groupId, newGroupName, alert, ct, alertRules ? new AlertRulesPost(alertPct, alertKinds ?? []) : null), returnUrl, ct);

    [HttpPost("move")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Move(long id, long? groupId, string? newGroupName, string? returnUrl, CancellationToken ct) =>
        await Changed(userId => targets.MoveAsync(userId, id, groupId, newGroupName, ct), returnUrl, ct);

    [HttpPost("remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(long id, string? returnUrl, CancellationToken ct) =>
        await Changed(userId => targets.RemoveAsync(userId, id, ct), returnUrl, ct);

    [HttpPost("groups/create")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateGroup(string? name, string? returnUrl, CancellationToken ct) =>
        await Changed(userId => targets.CreateGroupAsync(userId, name, ct), returnUrl, ct);

    [HttpPost("groups/rename")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RenameGroup(long id, string? name, string? returnUrl, CancellationToken ct) =>
        await Changed(userId => targets.RenameGroupAsync(userId, id, name, ct), returnUrl, ct);

    [HttpPost("groups/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteGroup(long id, string? returnUrl, CancellationToken ct) =>
        await Changed(userId => targets.DeleteGroupAsync(userId, id, ct), "/intel/targets", ct);

    [HttpPost("alerts/read")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReadAlerts(string? returnUrl, CancellationToken ct) =>
        await Changed(async userId =>
        {
            await targets.MarkAlertsReadAsync(userId, ct);
            return TargetChange.Done;
        }, returnUrl, ct);

    private async Task<long?> UserIdAsync(CancellationToken ct) => (await me.GetAsync(ct)) is { IsSignedIn: true, UserId: { } id } ? id : null;

    private async Task<IActionResult> Changed(Func<long, Task<TargetChange>> change, string? returnUrl, CancellationToken ct)
    {
        if (await UserIdAsync(ct) is not { } userId)
            return LocalRedirect("/signin?returnUrl=" + Uri.EscapeDataString("/intel/targets"));
        var outcome = await change(userId);
        var path = Back(returnUrl);
        // Only the targets page itself shows the notice; a change made from another page goes back there without one.
        if (!path.StartsWith("/intel/targets", StringComparison.OrdinalIgnoreCase))
            return LocalRedirect(path);
        var separator = path.Contains('?') ? "&" : "?";
        return LocalRedirect(path + separator + "done=" + Codes[outcome]);
    }

    /// <summary>The page to return to: the posted address when it is on this site, else the list. Any earlier notice is dropped.</summary>
    private string Back(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl) || !Url.IsLocalUrl(returnUrl) || returnUrl.StartsWith("//", StringComparison.Ordinal) || returnUrl.Contains('\\'))
            return "/intel/targets";
        // The notice parameters are always appended last, so everything from "?done=" or "&done=" on is the old notice.
        var q = returnUrl.IndexOf("?done=", StringComparison.Ordinal);
        if (q < 0)
            q = returnUrl.IndexOf("&done=", StringComparison.Ordinal);
        return q > 0 ? returnUrl[..q] : returnUrl;
    }
}
