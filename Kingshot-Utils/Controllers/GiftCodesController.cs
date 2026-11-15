using Kingshot_Utils.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

/// <summary>One code on the public list. <see cref="IsNew"/>: published within the owner's "new" window.</summary>
public sealed record GiftCodeCard(string Code, DateTime? ExpiresUtc, bool IsNew);

/// <param name="Intro">The owner's text above the list, or null for the built-in line.</param>
/// <param name="AutoRedeem">Whether the visitor may use auto-redeem (the page links to it).</param>
public sealed record GiftCodesPageVm(IReadOnlyList<GiftCodeCard> Codes, string RedeemPageUrl, string? Intro, bool AutoRedeem);

/// <summary>One active code on a player's status page, with that player's result. Status: none, or a redemption status.</summary>
public sealed record GiftCodeMeRow(long CodeId, string Code, DateTime? ExpiresUtc, string Status, string? Message);

/// <param name="Player">The registration for <see cref="GovernorId"/>, or null when the ID is not registered.</param>
/// <param name="Notice">Whitelisted outcome code of the last action (<c>GiftCodes.Me.Notice.{code}</c>).</param>
public sealed record GiftCodeMeVm(
    string? GovernorId,
    GiftCodePlayer? Player,
    IReadOnlyList<GiftCodeMeRow> Codes,
    Kingshot_Utils.Security.RecaptchaWidget? Recaptcha,
    string? Notice,
    bool InputInvalid,
    bool RunsPaused,
    string RedeemPageUrl
);

/// <summary>The public list of active gift codes, and auto-redeem: register an ID, see its results, redeem one code now.</summary>
[Route("gift-codes")]
public sealed class GiftCodesController(
    GiftCodeStore codes,
    GiftCodePlayers players,
    GiftRedeemService redeem,
    RecaptchaValidator recaptcha,
    IAccessService access,
    SafeSiteSettings settings,
    TimeProvider time
) : Controller
{
    private static readonly string[] Notices =
    [
        "registered",
        "registered-unverified",
        "already",
        "removed",
        "invalid-id",
        "not-found",
        "not-allowed",
        "captcha",
        "not-registered",
        "code-not-active",
        "paused",
        "postponed",
        "result-success",
        "result-already",
        "result-invalid",
        "result-dead",
        "result-rejected",
        "result-retry",
        "result-manual",
    ];

    [HttpGet("")]
    [RequireFeature(GiftCodeFeatures.List)]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var window = TimeSpan.FromHours(Math.Clamp(s.GiftCodeNewBadgeHours, 0, 720));
        var cards = (await codes.ActiveAsync(ct))
            .Select(c => new GiftCodeCard(c.Code, c.ExpiresUtc, window > TimeSpan.Zero && c.PublishedUtc is { } p && now - p < window))
            .ToList();
        return View(
            new GiftCodesPageVm(
                cards,
                s.GiftCodeRedeemPageUrl,
                string.IsNullOrWhiteSpace(s.GiftCodesIntro) ? null : s.GiftCodesIntro,
                await access.CanAsync(GiftCodeFeatures.Redeem, ct)
            )
        );
    }

    /// <summary>The status page for one ID (or the registration form when none is given or it is not registered).</summary>
    [HttpGet("me")]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Me(string? id, string? done, CancellationToken ct)
    {
        var notice = Notices.FirstOrDefault(n => n == done);
        if (string.IsNullOrWhiteSpace(id))
            return await MePageAsync(null, notice, false, ct);
        if (!IdParsing.TryParseGovernorId(id, out var gid))
            return await MePageAsync(id, "invalid-id", true, ct);
        return await MePageAsync(gid, notice, false, ct);
    }

    private async Task<IActionResult> MePageAsync(string? governorId, string? notice, bool invalid, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var player = governorId is not null && !invalid ? await players.GetAsync(governorId, ct) : null;
        var rows = new List<GiftCodeMeRow>();
        if (player is not null)
        {
            var results = (await redeem.ResultsForAsync(player.GovernorId, ct)).ToDictionary(r => r.CodeId);
            foreach (var c in await codes.ActiveAsync(ct))
            {
                var r = results.GetValueOrDefault(c.Id);
                rows.Add(new GiftCodeMeRow(c.Id, c.Code, c.ExpiresUtc, r?.Status ?? "none", r?.LastMessage));
            }
        }

        var siteKey = player is null ? await recaptcha.WidgetAsync(ct) : null;
        if (siteKey is not null)
            SecurityHeaders.AllowRecaptcha(HttpContext);
        var paused = (await redeem.StateAsync(ct)).IsPaused(time.GetUtcNow().UtcDateTime);
        if (invalid)
            Response.StatusCode = StatusCodes.Status400BadRequest;
        return View("Me", new GiftCodeMeVm(governorId, player, rows, siteKey, notice, invalid, paused, s.GiftCodeRedeemPageUrl));
    }

    [HttpPost("me/register")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Register([FromForm] string? governorId, CancellationToken ct)
    {
        if (!await recaptcha.PassesAsync(Request.Form[RecaptchaValidator.FormField], ClientIp.Of(HttpContext), RecaptchaValidator.ActionRegister, ct))
            return await MePageAsync(governorId, "captcha", false, ct);

        var outcome = await players.RegisterSelfAsync(governorId, ct);
        return outcome.Result switch
        {
            RegisterResult.Registered => Redirect(MeUrl(outcome.GovernorId!, outcome.Verified ? "registered" : "registered-unverified")),
            RegisterResult.AlreadyRegistered => Redirect(MeUrl(outcome.GovernorId!, "already")),
            RegisterResult.InvalidId => await MePageAsync(governorId, "invalid-id", true, ct),
            RegisterResult.NotFound => await MePageAsync(null, "not-found", false, ct),
            _ => await MePageAsync(null, "not-allowed", false, ct),
        };
    }

    [HttpPost("me/remove")]
    [ValidateAntiForgeryToken]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Remove([FromForm] string? governorId, CancellationToken ct)
    {
        if (IdParsing.TryParseGovernorId(governorId, out var gid))
            await players.RemoveAsync(gid, ct);
        return Redirect("/gift-codes/me?done=removed");
    }

    [HttpPost("me/redeem")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> RedeemNow([FromForm] string? governorId, [FromForm] long codeId, CancellationToken ct)
    {
        if (!IdParsing.TryParseGovernorId(governorId, out var gid))
            return await MePageAsync(governorId, "invalid-id", true, ct);
        var (result, outcome) = await redeem.RedeemNowAsync(gid, codeId, ct);
        var notice = result switch
        {
            RedeemNowResult.NotRegistered => "not-registered",
            RedeemNowResult.CodeNotActive => "code-not-active",
            RedeemNowResult.Paused => "paused",
            RedeemNowResult.Postponed => "postponed",
            _ => outcome switch
            {
                RedeemOutcome.Success => "result-success",
                RedeemOutcome.AlreadyRedeemed => "result-already",
                RedeemOutcome.InvalidId => "result-invalid",
                RedeemOutcome.CodeDead => "result-dead",
                RedeemOutcome.Rejected => "result-rejected",
                RedeemOutcome.NeedsManual => "result-manual",
                _ => "result-retry",
            },
        };
        return Redirect(MeUrl(gid, notice));
    }

    private static string MeUrl(string governorId, string notice) => $"/gift-codes/me?id={governorId}&done={notice}";
}
