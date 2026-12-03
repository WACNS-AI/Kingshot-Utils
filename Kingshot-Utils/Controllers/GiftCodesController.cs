using Kingshot_Utils.Access;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Controllers;

/// <summary>One code on the public list. <see cref="IsNew"/>: published within the owner's "new" window.</summary>
public sealed record GiftCodeCard(string Code, DateTime? ExpiresUtc, bool IsNew);

/// <param name="Codes">The active codes, one page.</param>
/// <param name="Summary">The hero numbers: how many are active and when the first expires.</param>
/// <param name="Past">Ended and expired codes, one page; null when the fold is closed and not loaded, or ShowPast is off.</param>
/// <param name="ShowPast">The past fold exists at all (the owner's setting).</param>
/// <param name="PastOpen">The visitor asked for the fold open (<c>?open=past</c> or <c>?past</c>).</param>
/// <param name="PastTotal">How many past codes there are; only known when <paramref name="Past"/> was loaded.</param>
/// <param name="Intro">The owner's text above the list, or null for the built-in line.</param>
/// <param name="AutoRedeem">Whether the visitor may use auto-redeem (the page links to it).</param>
public sealed record GiftCodesPageVm(
    Paged<GiftCodeCard> Codes,
    ActiveSummary Summary,
    Paged<GiftCodeCard>? Past,
    bool ShowPast,
    bool PastOpen,
    long? PastTotal,
    string RedeemPageUrl,
    string? Intro,
    bool AutoRedeem
);

/// <summary>One active code on a player's status page, with that player's result. Status: none, or a redemption status.</summary>
public sealed record GiftCodeMeRow(long CodeId, string Code, DateTime? ExpiresUtc, string Status, string? Message);

/// <param name="Player">The registration for <see cref="GovernorId"/>, or null when the ID is not registered.</param>
/// <param name="Notice">Whitelisted outcome code of the last action (<c>GiftCodes.Me.Notice.{code}</c>).</param>
public sealed record GiftCodeMeVm(
    string? GovernorId,
    GiftCodePlayer? Player,
    Paged<GiftCodeMeRow> Codes,
    Kingshot_Utils.Security.RecaptchaWidget? Recaptcha,
    string? Notice,
    bool InputInvalid,
    bool RunsPaused,
    string RedeemPageUrl
)
{
    /// <summary>Signed in without a linked governor ID: the page asks them to link one first.</summary>
    public bool NeedsLink { get; init; }

    /// <summary>The page is the visitor's own player (false: the owner looking at someone else's, from admin).</summary>
    public bool Own { get; init; } = true;

    /// <summary>Active codes this player has claimed (success or already redeemed), out of all active codes.</summary>
    public long Claimed { get; init; }

    /// <summary>All active codes, claimed or not: the denominator of the progress line.</summary>
    public long TotalActive { get; init; }

    /// <summary>The ID can be registered, or turned back on after registering moved behind sign-in.</summary>
    public bool CanRegister => Own && GovernorId is not null && (Player is null || Player.PausedReason == GiftRedeemService.PlayerPausedReregister);
}

/// <summary>The public list of active gift codes, and auto-redeem: register an ID, see its results, redeem one code now.</summary>
[Route("gift-codes")]
public sealed class GiftCodesController(
    GiftCodeStore codes,
    GiftCodePlayers players,
    GiftRedeemService redeem,
    RecaptchaValidator recaptcha,
    IAccessService access,
    SafeSiteSettings settings,
    TimeProvider time,
    Accounts.CurrentVisitor visitor,
    Accounts.GovernorLinkStore links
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
        "not-yours",
    ];

    [HttpGet("")]
    [RequireFeature(GiftCodeFeatures.List)]
    public async Task<IActionResult> Index(int? page, int? past, string? open, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var window = TimeSpan.FromHours(Math.Clamp(s.GiftCodeNewBadgeHours, 0, 720));
        bool IsNew(GiftCode c) => window > TimeSpan.Zero && c.PublishedUtc is { } p && now - p < window;
        var size = s.ListPageSize;

        var active = await codes.ActivePagedAsync(PageRequest.From(page, size), ct);
        var cards = new Paged<GiftCodeCard>(
            active.Items.Select(c => new GiftCodeCard(c.Code, c.ExpiresUtc, IsNew(c))).ToList(),
            active.Page,
            active.Size,
            active.Total
        );
        var summary = await codes.ActiveSummaryAsync(ct);

        var pastOpen = open == "past" || past is not null;
        Paged<GiftCodeCard>? pastCards = null;
        if (s.GiftCodesShowPast && pastOpen)
        {
            var ended = await codes.PastPagedAsync(PageRequest.From(past, size), ct);
            pastCards = new Paged<GiftCodeCard>(
                ended.Items.Select(c => new GiftCodeCard(c.Code, c.ExpiresUtc, false)).ToList(),
                ended.Page,
                ended.Size,
                ended.Total
            );
        }

        return View(
            new GiftCodesPageVm(
                cards,
                summary,
                pastCards,
                s.GiftCodesShowPast,
                pastOpen,
                pastCards?.Total,
                s.GiftCodeRedeemPageUrl,
                string.IsNullOrWhiteSpace(s.GiftCodesIntro) ? null : s.GiftCodesIntro,
                await access.CanAsync(GiftCodeFeatures.Redeem, ct)
            )
        );
    }

    /// <summary>
    /// The status page of the visitor's own player: the governor ID linked to their account. It needs sign-in and shows no
    /// one else's ID (IDs are public on every roster). The owner may open any ID (the admin pages link here).
    /// </summary>
    [HttpGet("me")]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Me(string? id, string? done, int? page, CancellationToken ct)
    {
        var notice = Notices.FirstOrDefault(n => n == done);
        if (!visitor.IsSignedIn && !visitor.IsOwner)
            return SignIn();

        if (visitor.IsOwner && IdParsing.TryParseGovernorId(id, out var any) && any != await OwnIdAsync(ct))
            return await MePageAsync(any, notice, ct, own: false, page: page);
        if (await OwnIdAsync(ct) is not { } own)
            return await MePageAsync(null, notice, ct, needsLink: true, page: page);
        if (!string.IsNullOrWhiteSpace(id) && (!IdParsing.TryParseGovernorId(id, out var asked) || asked != own))
            notice = "not-yours";
        return await MePageAsync(own, notice, ct, page: page);
    }

    /// <summary>The governor ID linked to the signed-in account, or null.</summary>
    private async Task<string?> OwnIdAsync(CancellationToken ct) =>
        visitor.UserId is { } userId ? (await links.GetAsync(userId, ct))?.GovernorId : null;

    /// <summary>The ID a POST may act on: the visitor's own linked ID, or (for the owner) the ID posted.</summary>
    private async Task<string?> ActOnAsync(string? posted, CancellationToken ct)
    {
        if (visitor.IsOwner && IdParsing.TryParseGovernorId(posted, out var any))
            return any;
        return await OwnIdAsync(ct);
    }

    private RedirectResult SignIn() => Redirect("/signin?returnUrl=" + Uri.EscapeDataString("/gift-codes/me"));

    private async Task<IActionResult> MePageAsync(
        string? governorId,
        string? notice,
        CancellationToken ct,
        bool needsLink = false,
        bool own = true,
        int? page = null
    )
    {
        var s = await settings.GetAsync(ct);
        var player = governorId is not null ? await players.GetAsync(governorId, ct) : null;
        var codesPage = new Paged<GiftCodeMeRow>([], 1, s.ListPageSize, 0);
        var claimed = 0L;
        var totalActive = 0L;
        if (player is not null)
        {
            var active = await codes.ActivePagedAsync(PageRequest.From(page, s.ListPageSize), ct);
            var ids = active.Items.Select(c => c.Id).ToList();
            var results = (await redeem.ResultsForAsync(player.GovernorId, ids, ct)).ToDictionary(r => r.CodeId);
            var rows = active
                .Items.Select(c =>
                {
                    var r = results.GetValueOrDefault(c.Id);
                    return new GiftCodeMeRow(c.Id, c.Code, c.ExpiresUtc, r?.Status ?? "none", r?.LastMessage);
                })
                .ToList();
            codesPage = new Paged<GiftCodeMeRow>(rows, active.Page, active.Size, active.Total);
            (claimed, totalActive) = await redeem.ClaimProgressAsync(player.GovernorId, ct);
        }

        var vm = new GiftCodeMeVm(governorId, player, codesPage, null, notice, false, false, s.GiftCodeRedeemPageUrl)
        {
            NeedsLink = needsLink,
            Own = own,
            Claimed = claimed,
            TotalActive = totalActive,
        };
        var siteKey = vm.CanRegister ? await recaptcha.WidgetAsync(ct) : null;
        if (siteKey is not null)
            SecurityHeaders.AllowRecaptcha(HttpContext);
        var paused = (await redeem.StateAsync(ct)).IsPaused(time.GetUtcNow().UtcDateTime);
        return View("Me", vm with { Recaptcha = siteKey, RunsPaused = paused });
    }

    /// <summary>Registers (or turns back on) the visitor's own linked ID. The form posts no ID: it is always the linked one.</summary>
    [HttpPost("me/register")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Register(CancellationToken ct)
    {
        if (!visitor.IsSignedIn)
            return SignIn();
        if (await OwnIdAsync(ct) is not { } own)
            return Redirect("/gift-codes/me");
        if (!await recaptcha.PassesAsync(Request.Form[RecaptchaValidator.FormField], ClientIp.Of(HttpContext), RecaptchaValidator.ActionRegister, ct))
            return await MePageAsync(own, "captcha", ct);

        var outcome = await players.RegisterSelfAsync(own, ct);
        return outcome.Result switch
        {
            RegisterResult.Registered => Redirect(MeUrl(outcome.Verified ? "registered" : "registered-unverified")),
            RegisterResult.AlreadyRegistered => Redirect(MeUrl("already")),
            RegisterResult.NotFound => await MePageAsync(own, "not-found", ct),
            RegisterResult.InvalidId => await MePageAsync(own, "invalid-id", ct),
            _ => await MePageAsync(own, "not-allowed", ct),
        };
    }

    [HttpPost("me/remove")]
    [ValidateAntiForgeryToken]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Remove([FromForm] string? governorId, CancellationToken ct)
    {
        if (!visitor.IsSignedIn && !visitor.IsOwner)
            return SignIn();
        if (await ActOnAsync(governorId, ct) is { } gid)
            await players.RemoveAsync(gid, ct);
        return Redirect("/gift-codes/me?done=removed");
    }

    [HttpPost("me/redeem")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    [Diagnostics.RequestDeadline(Diagnostics.DeadlineKind.Long)] // redeeming runs up to 4 minutes; the attribute goes away when it moves off the request
    public async Task<IActionResult> RedeemNow([FromForm] string? governorId, [FromForm] long codeId, CancellationToken ct)
    {
        if (!visitor.IsSignedIn && !visitor.IsOwner)
            return SignIn();
        if (await ActOnAsync(governorId, ct) is not { } gid)
            return Redirect("/gift-codes/me");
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
        return Redirect(visitor.IsOwner && gid != await OwnIdAsync(ct) ? $"/gift-codes/me?id={gid}&done={notice}" : MeUrl(notice));
    }

    private static string MeUrl(string notice) => $"/gift-codes/me?done={notice}";
}
