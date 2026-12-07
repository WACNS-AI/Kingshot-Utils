using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Eligibility;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Security;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.GiftCodes.Controllers;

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
    Accounts.GovernorLinkStore links,
    ClaimRunStore runs,
    ClaimRunWorker runWorker,
    IEligibility eligibility,
    IMeAccessor meAccessor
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
        "busy",
        "interrupted",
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
            active.Items.Select(c => new GiftCodeCard(c.Code, c.ExpiresUtc, IsNew(c), c.PublishedUtc ?? c.FirstSeenUtc)).ToList(),
            active.Page,
            active.Size,
            active.Total
        );
        var summary = await codes.ActiveSummaryAsync(ct);
        // The page's freshness: how long ago the newest listed code was published.
        var newest = await codes.LastPublishedUtcAsync(ct);
        var freshness = new DataStatusVm(
            false,
            newest is { } n ? new DateTimeOffset(DateTime.SpecifyKind(n, DateTimeKind.Utc)) : null,
            null,
            null,
            newest is { } n2 ? (int)Math.Max(0, (now - n2).TotalSeconds) : null
        );

        var pastOpen = open == "past" || past is not null;
        Paged<GiftCodeCard>? pastCards = null;
        if (s.GiftCodesShowPast && pastOpen)
        {
            var ended = await codes.PastPagedAsync(PageRequest.From(past, size), ct);
            pastCards = new Paged<GiftCodeCard>(
                ended.Items.Select(c => new GiftCodeCard(c.Code, c.ExpiresUtc, false, c.PublishedUtc ?? c.FirstSeenUtc)).ToList(),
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
                await access.CanAsync(GiftCodeFeatures.Redeem, ct),
                freshness
            )
        );
    }

    /// <summary>
    /// The status page of the visitor's own player: the governor ID linked to their account. It needs sign-in and shows no
    /// one else's ID (IDs are public on every roster). The owner may open any ID (the admin pages link here).
    /// </summary>
    [HttpGet("me")]
    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)] // it can show a run in progress
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> Me(string? id, string? done, long? run, int? page, CancellationToken ct)
    {
        var notice = Notices.FirstOrDefault(n => n == done);
        if (!visitor.IsSignedIn && !visitor.IsOwner)
            return SignIn();

        if (visitor.IsOwner && IdParsing.TryParseGovernorId(id, out var any) && any != await OwnIdAsync(ct))
            return await MePageAsync(any, notice, ct, own: false, page: page, runId: run);
        if (await OwnIdAsync(ct) is not { } own)
            return await MePageAsync(null, notice, ct, needsLink: true, page: page);
        if (!string.IsNullOrWhiteSpace(id) && (!IdParsing.TryParseGovernorId(id, out var asked) || asked != own))
            notice = "not-yours";
        return await MePageAsync(own, notice, ct, page: page, runId: run);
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
        int? page = null,
        long? runId = null
    )
    {
        var s = await settings.GetAsync(ct);
        var (run, runNotice) = await FollowedRunAsync(runId, governorId, ct);
        notice = runNotice ?? notice;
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

        // The decisions the page, the Home card and the POSTs share (the owner looking at someone else's player is not asked).
        var asking = own && governorId is not null && !visitor.IsOwner;
        var vm = new GiftCodeMeVm(governorId, player, codesPage, null, notice, false, false, s.GiftCodeRedeemPageUrl)
        {
            RedeemNow = asking ? await eligibility.EvaluateAsync(new EligibilityRequest(EligibilityActions.GiftCodesRedeemNow, governorId), ct) : null,
            ClaimAll = asking ? await eligibility.EvaluateAsync(new EligibilityRequest(EligibilityActions.GiftCodesClaimAll, governorId), ct) : null,
            NeedsLink = needsLink,
            Own = own,
            Claimed = claimed,
            TotalActive = totalActive,
            Run = run,
            PollSeconds = s.ClaimPollSeconds,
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

        var outcome = await players.RegisterSelfAsync(own, await meAccessor.GetAsync(ct), ct);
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

    /// <summary>
    /// Starts a one-code run for "Redeem now" and answers at once; the page follows the run (<c>?run=</c>) and ends on the
    /// notice the old inline redeem produced. Every check that came before the redeem still comes before the run.
    /// </summary>
    [HttpPost("me/redeem")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    [Diagnostics.RequestDeadline(Diagnostics.DeadlineKind.Long)] // only the owner without a site account redeems on the request (up to 4 minutes); everyone else gets a run
    public async Task<IActionResult> RedeemNow([FromForm] string? governorId, [FromForm] long codeId, CancellationToken ct)
    {
        if (!visitor.IsSignedIn && !visitor.IsOwner)
            return SignIn();
        if (await ActOnAsync(governorId, ct) is not { } gid)
            return Redirect("/gift-codes/me");
        var url = visitor.IsOwner && gid != await OwnIdAsync(ct) ? $"/gift-codes/me?id={gid}&" : "/gift-codes/me?";
        if (visitor.UserId is not { } userId)
            return await RedeemInlineAsync(gid, codeId, url, ct); // the owner's Admin cookie alone has no account to own a run

        // The same rule the page showed: a linked player redeems their own code (rule giftcodes.redeem-now).
        if (!(await eligibility.EvaluateAsync(new EligibilityRequest(EligibilityActions.GiftCodesRedeemNow, gid), ct)).Allowed)
            return Redirect(url + "done=not-allowed");

        var now = time.GetUtcNow().UtcDateTime;
        if (await codes.GetAsync(codeId, ct) is not { Status: GiftCodeStatus.Active } code || code.ExpiresUtc is { } expires && expires <= now)
            return Redirect(url + "done=code-not-active");

        if (await runs.TryStartAsync(userId, gid, [(code.Id, code.Code)], capped: false, ct) is not { } runId)
            return Redirect(url + "done=busy");
        runWorker.Enqueue(runId);
        return Redirect(url + $"run={runId}");
    }

    /// <summary>The old way, kept for the owner signed in with only the Admin cookie: redeems on the request and ends on the notice.</summary>
    private async Task<IActionResult> RedeemInlineAsync(string gid, long codeId, string url, CancellationToken ct)
    {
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
        return Redirect(url + $"done={notice}");
    }

    /// <summary>
    /// The run named by <c>?run=</c>, only when it is the visitor's own and was for <paramref name="governorId"/> (anyone
    /// else's, an unknown id and a run for another ID all show nothing). Active: the run, to show progress. Finished: the
    /// notice it ends on, the same one the inline redeem used to give.
    /// </summary>
    private async Task<(ClaimRun? Active, string? Notice)> FollowedRunAsync(long? runId, string? governorId, CancellationToken ct)
    {
        if (runId is not { } id || visitor.UserId is not { } userId || governorId is null)
            return (null, null);
        if (await runs.GetAsync(id, ct) is not { } run || run.UserId != userId || run.GovernorId != governorId)
            return (null, null);
        return run.Active ? (run, null) : (null, NoticeFor(run));
    }

    /// <summary>The notice a finished one-code run ends on: the early stops first, then the code's outcome.</summary>
    private static string NoticeFor(ClaimRun run) =>
        run.Status == "interrupted" ? "interrupted"
        : run.Stop switch
        {
            ClaimStop.NotEligible => "not-registered",
            ClaimStop.Paused => "paused",
            ClaimStop.Postponed => "postponed",
            _ => run.Codes.FirstOrDefault()?.Result switch
            {
                ClaimRun.Skipped => "code-not-active",
                nameof(RedeemOutcome.Success) => "result-success",
                nameof(RedeemOutcome.AlreadyRedeemed) => "result-already",
                nameof(RedeemOutcome.InvalidId) => "result-invalid",
                nameof(RedeemOutcome.CodeDead) => "result-dead",
                nameof(RedeemOutcome.Rejected) => "result-rejected",
                nameof(RedeemOutcome.NeedsManual) => "result-manual",
                _ => "result-retry",
            },
        };

    private static string MeUrl(string notice) => $"/gift-codes/me?done={notice}";
}
