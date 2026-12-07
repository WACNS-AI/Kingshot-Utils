using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Verification.Controllers;

/// <summary>
/// <c>/account/verify</c>: the quick check (rename). The player gets a short code, adds it to the governor name in the game, and presses Check;
/// the site reads the name from game data. The screenshot card arrives with the screenshot reader (S8-g). Every step is a plain form post that
/// redirects back; the page's script only repeats the check without a reload.
/// </summary>
[Route("account/verify")]
public sealed class VerifyController(
    CurrentVisitor visitor,
    IMeAccessor me,
    IVerificationService verification,
    IGovernorVerification verified,
    ISettings settings,
    GovernorLinkStore links,
    IPlayerPrivacy privacy,
    IStringLocalizer<SharedResource> L,
    TimeProvider time
) : Controller
{
    private const string MessageKey = "verify.message";

    [HttpGet("")]
    public async Task<IActionResult> Index(string? id, CancellationToken ct)
    {
        Response.Headers["Cache-Control"] = "private, no-store";
        Response.Headers["X-Robots-Tag"] = "noindex";
        return View(await PageAsync(id, ct));
    }

    private async Task<VerifyPageModel> PageAsync(string? id, CancellationToken ct)
    {
        var maxChecks = await settings.GetAsync(VerifySettings.MaxChecks, ct);
        var poll = await settings.GetAsync(VerifySettings.PollSeconds, ct);
        var ttl = await settings.GetAsync(VerifySettings.TtlMinutes, ct);
        var steps = VerifySettings.StepsFor(await settings.GetAsync(VerifySettings.RenameSteps, ct), CultureInfo.CurrentUICulture.Name) ?? L["Verify.Rename.StepsDefault"].Value;
        var message = ReadMessage();

        VerifyPageModel Make(string state, MeContext? ctx = null, VerificationInfo? v = null, VerificationAttempt? a = null, bool renameOn = true, string? claim = null) =>
            new(state, claim ?? ctx?.Governor?.GovernorId, claim is null ? ctx?.Governor?.Nickname : null, v, a, maxChecks, poll, ttl, steps, message, ctx?.Governor?.OptedOut ?? false, renameOn, claim);

        if (visitor.UserId is not { } userId)
            return Make(VerifyPageModel.SignedOut);
        var master = await settings.GetAsync(VerifySettings.Enabled, ct);
        var rename = master && await settings.GetAsync(VerifySettings.RenameEnabled, ct);
        var ctx = await me.GetAsync(ct);

        // An ID another account holds: the claim path (the page switches to it).
        if (IdParsing.TryParseGovernorId(id, out var gid) && ctx.Governor?.GovernorId != gid && await links.HolderOfAsync(gid, ct) is { } holder && holder != userId)
        {
            var open = await verification.OpenRenameAsync(userId, ct);
            var mine = open is { ClaimId: not null } o && o.GovernorId == gid ? o : null;
            if (!rename)
                return Make(VerifyPageModel.Off, ctx, null, null, false, gid);
            return Make(mine is null ? VerifyPageModel.Ready : VerifyPageModel.Code, ctx, null, mine, true, gid);
        }

        if (ctx.Level == VerificationLevel.None || ctx.Governor is null)
            return Make(VerifyPageModel.NotLinked, ctx);
        if (ctx.Level == VerificationLevel.Verified)
            return Make(VerifyPageModel.Verified_, ctx, await verified.GetAsync(userId, ct));
        if (!rename)
            return Make(VerifyPageModel.Off, ctx, null, null, false);
        var attempt = await verification.OpenRenameAsync(userId, ct);
        if (attempt is not null && (attempt.GovernorId != ctx.Governor.GovernorId || attempt.ClaimId is not null))
            attempt = null; // a code for another player or claim is not shown against this one
        return Make(attempt is null ? VerifyPageModel.Ready : VerifyPageModel.Code, ctx, null, attempt, true);
    }

    [HttpPost("start")]
    [Audit("verify.start")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Start([FromForm] string? id, CancellationToken ct)
    {
        var userId = visitor.UserId!.Value;
        var claim = IdParsing.TryParseGovernorId(id, out var gid) ? gid : null;
        var result = claim is null
            ? await verification.StartRenameAsync(userId, ct)
            : await verification.StartRenameForClaimAsync(userId, claim, ct);
        if (result.State == StartState.NotHeld && claim is not null)
            return Redirect("/account/verify"); // the ID is free or already the account's own: the plain path
        Remember(result.State switch
        {
            StartState.RateLimited => Message("error", L["Verify.State.RateLimited", (result.RetryMinutes ?? 1).ToString(CultureInfo.CurrentCulture)].Value),
            StartState.Disabled => Message("error", L["Verify.State.Off"].Value),
            StartState.RenameOff => Message("error", L["Verify.State.RenameOff"].Value),
            StartState.ClaimsOff => Message("error", L["Verify.State.ClaimsOff"].Value),
            StartState.ClaimLimit => Message("error", L["Verify.State.ClaimLimit"].Value),
            _ => null,
        });
        return Redirect(claim is null ? "/account/verify" : $"/account/verify?id={claim}");
    }

    [HttpPost("check")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Check([FromForm] long attemptId, [FromForm] string? id, CancellationToken ct)
    {
        var outcome = await verification.CheckRenameAsync(visitor.UserId!.Value, attemptId, ct);
        var message = Describe(outcome);
        if (WantsJson())
            return Json(message);
        Remember(message);
        return Redirect(IdParsing.TryParseGovernorId(id, out var gid) ? $"/account/verify?id={gid}" : "/account/verify");
    }

    [HttpPost("cancel")]
    [Audit("verify.cancel")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel([FromForm] long attemptId, [FromForm] string? id, CancellationToken ct)
    {
        await verification.CancelAsync(visitor.UserId!.Value, attemptId, ct);
        return Redirect(IdParsing.TryParseGovernorId(id, out var gid) ? $"/account/verify?id={gid}" : "/account/verify");
    }

    private bool WantsJson() => Request.Headers.Accept.Any(a => a?.Contains("application/json", StringComparison.OrdinalIgnoreCase) == true);

    private static VerifyMessage Message(string kind, string text, bool done = false, int checks = 0, int max = 0, int? retry = null) => new(kind, text, done, checks, max, retry);

    /// <summary>The line for one outcome. The code and the player's name are never put into a URL; the name appears only in this answer.</summary>
    private VerifyMessage Describe(CheckOutcome o)
    {
        var inv = CultureInfo.CurrentCulture;
        var checks = o.Attempt?.Checks ?? 0;
        var max = checks + o.ChecksLeft;
        string N(int n) => n.ToString(inv);
        return o.State switch
        {
            CheckState.Passed => Message("ok", L["Verify.State.Passed"].Value, true, checks, max),
            CheckState.PassedForOwner => Message("info", L["Verify.State.PassedForOwner"].Value, true, checks, max),
            CheckState.Refused => Message("error", L["Verify.State.Refused"].Value, true, checks, max),
            CheckState.NameMissing when o.SeenName is { Length: > 0 } seen => Message("info", L["Verify.State.NameMissing", seen].Value, o.ChecksLeft == 0, checks, max, o.RetrySeconds),
            CheckState.NameMissing => Message("info", L["Verify.State.NameMissingHidden"].Value, o.ChecksLeft == 0, checks, max, o.RetrySeconds),
            CheckState.NotFresh => Message("info", L["Verify.State.NotFresh", N(o.RetrySeconds ?? 20)].Value, o.ChecksLeft == 0, checks, max, o.RetrySeconds),
            CheckState.ApiDown => Message("error", L["Verify.State.ApiDown", ValidUntil(o.Attempt)].Value, o.ChecksLeft == 0, checks, max, o.RetrySeconds),
            CheckState.NotFound => Message("error", L["Verify.State.NotFound"].Value, true, checks, max),
            CheckState.UsedUp => Message("error", L["Verify.State.UsedUp"].Value, true, checks, max),
            CheckState.Expired => Message("error", L["Verify.State.Expired"].Value, true, checks, max),
            CheckState.RateLimited => Message("error", L["Verify.State.RateLimited", N(o.RetryMinutes ?? 10)].Value, true, checks, max),
            CheckState.Disabled => Message("error", L["Verify.State.Off"].Value, true, checks, max),
            CheckState.RenameOff => Message("error", L["Verify.State.RenameOff"].Value, true, checks, max),
            _ => Message("error", L["Verify.State.NotOpen"].Value, true, checks, max),
        };
    }

    private string ValidUntil(VerificationAttempt? a) =>
        a is null ? "" : a.ExpiresUtc.ToString("HH:mm", CultureInfo.InvariantCulture) + " UTC";

    private void Remember(VerifyMessage? message) => TempData[MessageKey] = message is null ? null : JsonSerializer.Serialize(message);

    private VerifyMessage? ReadMessage()
    {
        try
        {
            return TempData[MessageKey] is string json ? JsonSerializer.Deserialize<VerifyMessage>(json) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
