using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.GiftCodes.Sources;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>The gift-code settings as typed in admin.</summary>
public sealed class GiftCodeSettingsForm
{
    public bool CheckEnabled { get; set; }
    public int? IntervalMinutes { get; set; }
    public bool AutoPublishAll { get; set; }
    public int? NewBadgeHours { get; set; }
    public int? UnavailableRetryHours { get; set; }
    public int? FetchTimeoutSeconds { get; set; }
    public string? RedeemPageUrl { get; set; }
    public string? Intro { get; set; }
    public bool ShowPast { get; set; }
    public bool ExpiryCheckEnabled { get; set; }
    public int? ExpiryCheckHours { get; set; }
    public string? ExpiryCheckPlayer { get; set; }

    public static GiftCodeSettingsForm From(SiteSettings s) =>
        new()
        {
            CheckEnabled = s.GiftCodeCheckEnabled,
            IntervalMinutes = s.GiftCodeCheckIntervalMinutes,
            AutoPublishAll = s.GiftCodeAutoPublishAll,
            NewBadgeHours = s.GiftCodeNewBadgeHours,
            UnavailableRetryHours = s.GiftCodeUnavailableRetryHours,
            FetchTimeoutSeconds = s.GiftCodeFetchTimeoutSeconds,
            RedeemPageUrl = s.GiftCodeRedeemPageUrl,
            Intro = s.GiftCodesIntro,
            ShowPast = s.GiftCodesShowPast,
            ExpiryCheckEnabled = s.GiftCodeExpiryCheckEnabled,
            ExpiryCheckHours = s.GiftCodeExpiryCheckHours,
            ExpiryCheckPlayer = s.GiftCodeExpiryCheckPlayer,
        };
}

/// <summary>A source as typed in the "Add a source" form.</summary>
public sealed class GiftCodeSourceForm
{
    public string? Name { get; set; }
    public string? Url { get; set; }
    public string? Kind { get; set; }
    public string? StartMarker { get; set; }
    public string? EndMarker { get; set; }
    public bool Trusted { get; set; }
}

public sealed record AdminGiftCodesPageModel(
    GiftCodeSettingsForm Form,
    GiftCodeSourceForm SourceForm,
    IReadOnlyList<GiftCode> Pending,
    IReadOnlyList<GiftCode> Active,
    IReadOnlyList<GiftCode> Inactive,
    IReadOnlyList<GiftCodeSource> Sources,
    IReadOnlyList<string> Kinds,
    IReadOnlyList<GiftCodeRun> Runs,
    IReadOnlyList<string> Errors,
    string? Done,
    ExpiryCheckPlayer? ExpiryPlayer = null
);

/// <summary>
/// Owner-only gift codes: settings, the review queue, codes added and ended by hand, the sources, and the check log.
/// Every POST is audited by the global audit filter.
/// </summary>
[Route("admin/gift-codes")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminGiftCodesController(
    GiftCodeStore codes,
    GiftCodeSourceStore sources,
    GiftCodeCheckService checks,
    GiftCodeParsers parsers,
    GiftCodeFetcher fetcher,
    ISiteSettingsService settings,
    GiftCodePlayers players,
    GiftRedeemService redeem,
    GiftCodeExpiryCheck expiry,
    TimeProvider time
) : Controller
{
    public const int MaxIntro = 500;
    public const int RunsShown = 20;
    public const int InactiveShown = 20;

    private static readonly string[] DoneCodes =
    [
        "saved",
        "added",
        "ended",
        "approved",
        "approved-all",
        "rejected",
        "source-added",
        "source-changed",
        "source-removed",
        "checked",
        "expiry-recheck",
    ];

    private static readonly string[] ErrorCodes = ["missing", "code-invalid", "code-duplicate", "expiry-invalid", "test-unavailable"];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var errors = ErrorCodes.Where(c => c == error).ToList();
        return View(
            await PageAsync(GiftCodeSettingsForm.From(s), new GiftCodeSourceForm(), errors, DoneCodes.FirstOrDefault(c => c == done), ct)
        );
    }

    private async Task<AdminGiftCodesPageModel> PageAsync(
        GiftCodeSettingsForm form,
        GiftCodeSourceForm sourceForm,
        IReadOnlyList<string> errors,
        string? done,
        CancellationToken ct
    ) =>
        new(
            form,
            sourceForm,
            await codes.PendingAsync(ct),
            await codes.ActiveAsync(ct),
            await codes.RecentInactiveAsync(InactiveShown, ct),
            await sources.AllAsync(ct),
            parsers.Kinds,
            await checks.RecentRunsAsync(RunsShown, ct),
            errors,
            done,
            await expiry.PlayerAsync(await settings.GetAsync(ct), ct)
        );

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] GiftCodeSettingsForm form, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        var errors = new List<string>();
        if (form.IntervalMinutes is not (>= 5 and <= 1440))
            errors.Add("Interval");
        if (form.NewBadgeHours is not (>= 0 and <= 720))
            errors.Add("NewBadge");
        if (form.UnavailableRetryHours is not (>= 1 and <= 720))
            errors.Add("Retry");
        if (form.FetchTimeoutSeconds is not (>= 5 and <= 120))
            errors.Add("Timeout");
        var url = form.RedeemPageUrl?.Trim();
        if (!IsWebAddress(url))
            errors.Add("RedeemUrl");
        var intro = string.IsNullOrWhiteSpace(form.Intro) ? null : form.Intro.Trim();
        if (intro is { Length: > MaxIntro })
            errors.Add("Intro");
        // A form without the expiry fields keeps the stored values; a blank ID means "the earliest registered ID".
        var expiryHours = form.ExpiryCheckHours ?? current.GiftCodeExpiryCheckHours;
        if (expiryHours is not (>= 1 and <= 168))
            errors.Add("ExpiryHours");
        string? expiryPlayer = null;
        if (!string.IsNullOrWhiteSpace(form.ExpiryCheckPlayer))
        {
            if (Features.Input.IdParsing.TryParseGovernorId(form.ExpiryCheckPlayer, out var id))
                expiryPlayer = id;
            else
                errors.Add("ExpiryPlayer");
        }

        if (errors.Count > 0)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Index", await PageAsync(form, new GiftCodeSourceForm(), errors, null, ct));
        }

        await settings.SaveAsync(
            current with
            {
                GiftCodeCheckEnabled = form.CheckEnabled,
                GiftCodeCheckIntervalMinutes = form.IntervalMinutes!.Value,
                GiftCodeAutoPublishAll = form.AutoPublishAll,
                GiftCodeNewBadgeHours = form.NewBadgeHours!.Value,
                GiftCodeUnavailableRetryHours = form.UnavailableRetryHours!.Value,
                GiftCodeFetchTimeoutSeconds = form.FetchTimeoutSeconds!.Value,
                GiftCodeRedeemPageUrl = url!,
                GiftCodesIntro = intro,
                GiftCodesShowPast = form.ShowPast,
                GiftCodeExpiryCheckEnabled = form.ExpiryCheckEnabled,
                GiftCodeExpiryCheckHours = expiryHours,
                GiftCodeExpiryCheckPlayer = expiryPlayer,
            },
            ct
        );
        return Redirect("/admin/gift-codes?done=saved");
    }

    [HttpPost("codes")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Add([FromForm] string? code, [FromForm] string? expires, CancellationToken ct)
    {
        DateTime? expiresUtc = null;
        if (!string.IsNullOrWhiteSpace(expires))
        {
            // <input type="datetime-local"> sends yyyy-MM-ddTHH:mm; the form says the time is UTC.
            if (
                !DateTime.TryParseExact(
                    expires.Trim(),
                    ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss", "yyyy-MM-dd"],
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var parsed
                )
            )
                return Redirect("/admin/gift-codes?error=expiry-invalid");
            expiresUtc = DateTime.SpecifyKind(parsed, DateTimeKind.Utc);
        }

        return Redirect(
            await codes.AddByOwnerAsync(code, expiresUtc, ct) switch
            {
                AddResult.Added => "/admin/gift-codes?done=added",
                AddResult.Duplicate => "/admin/gift-codes?error=code-duplicate",
                _ => "/admin/gift-codes?error=code-invalid",
            }
        );
    }

    [HttpPost("codes/{id:long}/end")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> End(long id, CancellationToken ct) => Done(await codes.EndAsync(id, ct), "ended");

    [HttpPost("codes/{id:long}/approve")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Approve(long id, CancellationToken ct) => Done(await codes.ApproveAsync(id, ct), "approved");

    [HttpPost("codes/approve-all")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ApproveAll(CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var (total, paused) = await players.CountsAsync(ct);
        if (!s.GiftRedeemEnabled || total <= paused || (await redeem.StateAsync(ct)).IsPaused(time.GetUtcNow().UtcDateTime))
            return Redirect("/admin/gift-codes?error=test-unavailable#queue");
        return Redirect(
            await codes.ApproveAllAsync(ct) > 0 ? "/admin/gift-codes?done=approved-all#queue" : "/admin/gift-codes?error=missing#queue"
        );
    }

    [HttpPost("codes/{id:long}/reject")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject(long id, CancellationToken ct) => Done(await codes.RejectAsync(id, ct), "rejected");

    [HttpPost("sources")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddSource([FromForm] GiftCodeSourceForm form, CancellationToken ct)
    {
        var errors = new List<string>();
        var name = form.Name?.Trim();
        var url = form.Url?.Trim();
        var start = string.IsNullOrWhiteSpace(form.StartMarker) ? null : form.StartMarker.Trim();
        var end = string.IsNullOrWhiteSpace(form.EndMarker) ? null : form.EndMarker.Trim();
        var parser = parsers.Find(form.Kind);
        if (string.IsNullOrEmpty(name) || name.Length > GiftCodeSourceStore.MaxName)
            errors.Add("SourceName");
        if (!IsWebAddress(url) || url!.Length > GiftCodeSourceStore.MaxUrl)
            errors.Add("SourceUrl");
        if (parser is null)
            errors.Add("SourceKind");
        else if (parser.UsesMarkers && start is null)
            errors.Add("SourceStart");
        if (start is { Length: > GiftCodeSourceStore.MaxMarker } || end is { Length: > GiftCodeSourceStore.MaxMarker })
            errors.Add("SourceMarker");

        if (errors.Count > 0)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            return View("Index", await PageAsync(GiftCodeSettingsForm.From(await settings.GetAsync(ct)), form, errors, null, ct));
        }

        await sources.AddAsync(name!, url!, parser!.Kind, start, end, form.Trusted, ct);
        return Redirect("/admin/gift-codes?done=source-added");
    }

    [HttpPost("sources/{id:long}/{change}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangeSource(long id, string change, CancellationToken ct)
    {
        switch (change)
        {
            case "enable":
                return Done(await sources.SetEnabledAsync(id, true, ct), "source-changed");
            case "disable":
                return Done(await sources.SetEnabledAsync(id, false, ct), "source-changed");
            case "trust":
                return Done(await sources.SetTrustedAsync(id, true, ct), "source-changed");
            case "untrust":
                return Done(await sources.SetTrustedAsync(id, false, ct), "source-changed");
            case "retry":
                if ((await sources.AllAsync(ct)).FirstOrDefault(s => s.Id == id) is { } source)
                    fetcher.ForgetRobots(source.Url);
                return Done(await sources.ResetAsync(id, ct), "source-changed");
            case "remove":
                return Done(await sources.RemoveAsync(id, ct), "source-removed");
            default:
                return NotFound();
        }
    }

    /// <summary>Makes every listed code due for the expiry check; the job asks the game about them over the next minutes.</summary>
    [HttpPost("codes/recheck-expiry")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RecheckExpiry(CancellationToken ct)
    {
        await expiry.RecheckAllAsync(ct);
        return Redirect("/admin/gift-codes?done=expiry-recheck#codes");
    }

    /// <summary>Checks every source now, in this request (so it works on any node), and shows the run.</summary>
    [HttpPost("run")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Run(CancellationToken ct)
    {
        await checks.RunAsync(GiftCodeCheckService.TriggerManual, ct);
        return Redirect("/admin/gift-codes?done=checked#runs");
    }

    private RedirectResult Done(bool ok, string done) =>
        Redirect(ok ? "/admin/gift-codes?done=" + done : "/admin/gift-codes?error=missing");

    private static bool IsWebAddress(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" && !string.IsNullOrEmpty(uri.Host);
}
