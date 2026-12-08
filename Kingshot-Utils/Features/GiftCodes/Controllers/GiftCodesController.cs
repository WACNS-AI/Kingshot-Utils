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

/// <summary>Gift codes on one page: the public list with the visitor's status on every code, My panel, Claim all and Copy all; auto-redeem (register an ID, redeem one code now) posts here too.</summary>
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
    IMeAccessor meAccessor,
    GiftCodePagePlanner planner,
    GiftReceiptSeenStore receiptSeen,
    HomeClaimService claimService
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
        "nothing",
    ];

    [HttpGet("")]
    [RequireFeature(GiftCodeFeatures.List)]
    public async Task<IActionResult> Index(int? page, int? past, string? open, string? done, long? run, string? id, CancellationToken ct) =>
        await RenderAsync(Notices.FirstOrDefault(n => n == done), page, past, open, run, id, ct);

    /// <summary>
    /// The old per-player page. Everything it showed is on <c>/gift-codes</c> now, so it only forwards (302 for one release, then 301),
    /// keeping the notice, the followed run, the page number and (owner only) the ID.
    /// </summary>
    [HttpGet("me")]
    public IActionResult Me(string? id, string? done, long? run, int? page)
    {
        var query = new List<string>();
        if (Notices.FirstOrDefault(n => n == done) is { } notice)
            query.Add("done=" + notice);
        if (run is { } r)
            query.Add("run=" + r.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (page is { } p)
            query.Add("page=" + p.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (visitor.IsOwner && IdParsing.TryParseGovernorId(id, out var any))
            query.Add("id=" + any);
        return Redirect("/gift-codes" + (query.Count > 0 ? "?" + string.Join('&', query) : ""));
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

    private RedirectResult SignIn() => Redirect("/signin?returnUrl=" + Uri.EscapeDataString("/gift-codes"));

    private async Task<IActionResult> RenderAsync(string? notice, int? page, int? past, string? open, long? runId, string? id, CancellationToken ct)
    {
        var signedIn = visitor.IsSignedIn || visitor.IsOwner;
        string? governorId = null;
        var ownerView = false;
        var own = signedIn ? await OwnIdAsync(ct) : null;
        if (visitor.IsOwner && IdParsing.TryParseGovernorId(id, out var any) && any != own)
        {
            governorId = any;
            ownerView = true;
        }
        else
        {
            governorId = own;
            if (signedIn && !visitor.IsOwner && !string.IsNullOrWhiteSpace(id) && (!IdParsing.TryParseGovernorId(id, out var asked) || asked != own))
                notice = "not-yours";
        }

        if (!ownerView && Request.Query.ContainsKey("id"))
        {
            // Only the owner's view reads an ID; for anyone else it shows nothing, so no link, form or canonical address on the page echoes it.
            Request.QueryString = QueryString.Create(Request.Query.Where(q => !q.Key.Equals("id", StringComparison.OrdinalIgnoreCase)));
        }

        var (followed, runNotice) = await FollowedRunAsync(runId, governorId, ct);
        notice = runNotice ?? notice;
        var vm = await planner.BuildAsync(new GiftPageRequest(await meAccessor.GetAsync(ct), page, governorId, ownerView, notice, past, open, ownerView && followed is { } fr ? new ClaimRunVm(fr.Id, fr.Status, fr.Active, fr.Codes.Count(c => c.Result is not null), fr.Codes.Count, null) : null), ct);
        if (vm.Panel is { Register.Allowed: true, CanRegister: true })
        {
            var siteKey = await recaptcha.WidgetAsync(ct);
            if (siteKey is not null)
                SecurityHeaders.AllowRecaptcha(HttpContext);
            vm = vm with { Recaptcha = siteKey };
        }
        if (signedIn)
            Response.Headers.CacheControl = "private, no-store"; // it carries the visitor's own status
        return View("Index", vm);
    }

    /// <summary>Starts "Claim all" for the visitor's own player: the same service as the Home card, so both pages agree. Answers at once; the page follows the run.</summary>
    [HttpPost("claim-all")]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    [RequireFeature(GiftCodeFeatures.Redeem)]
    public async Task<IActionResult> ClaimAll(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return SignIn();
        var start = await claimService.StartAsync(userId, ct);
        return Redirect(
            start switch
            {
                { RunId: { } started, Refused: ClaimStop.None } => $"/gift-codes?run={started}",
                { Refused: ClaimStop.Busy } => "/gift-codes?done=busy",
                { Refused: ClaimStop.NotEligible } => "/gift-codes?done=not-allowed",
                _ => "/gift-codes?done=nothing",
            }
        );
    }

    /// <summary>
    /// Marks "Claimed for you" seen for the signed-in account: fired by the panel when it scrolls into view, or by its "Mark as seen"
    /// button without scripts. Answers 204 to a script (header <c>X-Requested-With</c>), else goes back to the page.
    /// </summary>
    [HttpPost("receipts/seen")]
    [ValidateAntiForgeryToken]
    [RequireFeature(GiftCodeFeatures.List)]
    public async Task<IActionResult> ReceiptsSeen(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return SignIn();
        await receiptSeen.MarkSeenAsync(userId, ct);
        Response.Headers.CacheControl = "private, no-store";
        return Request.Headers["X-Requested-With"] == "fetch" ? NoContent() : Redirect("/gift-codes#gift-receipts");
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
            return Redirect("/gift-codes");
        if (!await recaptcha.PassesAsync(Request.Form[RecaptchaValidator.FormField], ClientIp.Of(HttpContext), RecaptchaValidator.ActionRegister, ct))
            return await RenderAsync("captcha", null, null, null, null, null, ct);

        var outcome = await players.RegisterSelfAsync(own, await meAccessor.GetAsync(ct), ct);
        return outcome.Result switch
        {
            RegisterResult.Registered => Redirect(MeUrl(outcome.Verified ? "registered" : "registered-unverified")),
            RegisterResult.AlreadyRegistered => Redirect(MeUrl("already")),
            RegisterResult.NotFound => await RenderAsync("not-found", null, null, null, null, null, ct),
            RegisterResult.InvalidId => await RenderAsync("invalid-id", null, null, null, null, null, ct),
            _ => await RenderAsync("not-allowed", null, null, null, null, null, ct),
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
        return Redirect("/gift-codes?done=removed");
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
            return Redirect("/gift-codes");
        var url = visitor.IsOwner && gid != await OwnIdAsync(ct) ? $"/gift-codes?id={gid}&" : "/gift-codes?";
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
        var (result, outcome) = await redeem.RedeemNowAsync(gid, codeId, GiftRedeemService.ViaOwner, ct);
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
        if (run.Active)
            return (run, null);
        // A finished Claim all has many codes and its own result line on the panel; only a one-code run ends on a notice.
        return run.Codes.Count == 1 ? (null, NoticeFor(run)) : (null, null);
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

    private static string MeUrl(string notice) => $"/gift-codes?done={notice}";
}
