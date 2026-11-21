using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>The auto-redeem settings as typed. Tag lists are comma or space separated; a blank secret keeps the stored one.</summary>
public sealed class GiftRedeemSettingsForm
{
    public bool Enabled { get; set; }
    public int? PerMinute { get; set; }
    public int? MaxRetries { get; set; }
    public int? RetryDelayMinutes { get; set; }
    public int? PauseAfterInvalid { get; set; }
    public string? WhoMayRegister { get; set; }
    public string? AllianceTags { get; set; }
    public int? SyncHours { get; set; }
    public string? SyncLeavers { get; set; }
    public string? Endpoint { get; set; }
    public string? SigningKey { get; set; }

    public bool UseDirect { get; set; }
    public string? ProxyCheckUrl { get; set; }
    public int? ProxyCheckSeconds { get; set; }
    public bool RecaptchaEnabled { get; set; }
    public string? RecaptchaKind { get; set; }
    public string? RecaptchaSiteKey { get; set; }
    public string? RecaptchaSecret { get; set; }
    public double? RecaptchaMinScore { get; set; }

    public static GiftRedeemSettingsForm From(SiteSettings s) =>
        new()
        {
            Enabled = s.GiftRedeemEnabled,
            PerMinute = s.GiftRedeemPerMinute,
            MaxRetries = s.GiftRedeemMaxRetries,
            RetryDelayMinutes = s.GiftRedeemRetryDelayMinutes,
            PauseAfterInvalid = s.GiftRedeemPauseAfterInvalid,
            WhoMayRegister = s.GiftRedeemWhoMayRegister.ToString(),
            AllianceTags = string.Join(", ", s.GiftRedeemAllianceTags),
            SyncHours = s.GiftRedeemSyncHours,
            SyncLeavers = s.GiftRedeemSyncLeavers.ToString(),
            Endpoint = s.GiftRedeemEndpoint,
            SigningKey = s.GiftRedeemSigningKey,
            UseDirect = s.GiftRedeemUseDirect,
            ProxyCheckUrl = s.GiftRedeemProxyCheckUrl,
            ProxyCheckSeconds = s.GiftRedeemProxyCheckSeconds,
            RecaptchaEnabled = s.RecaptchaEnabled,
            RecaptchaKind = s.RecaptchaKind.ToString(),
            RecaptchaSiteKey = s.RecaptchaSiteKey,
            RecaptchaMinScore = s.RecaptchaMinScore,
        };
}

public sealed record AdminGiftRedeemPageModel(
    GiftRedeemSettingsForm Form,
    SiteSettings Settings,
    RedeemState State,
    bool Paused,
    IReadOnlyList<CodeProgress> Progress,
    long PendingWork,
    long Players,
    long PausedPlayers,
    IReadOnlyList<GiftCodePlayer> Recent,
    bool HasRecaptchaSecret,
    IReadOnlyList<string> Errors,
    string? Done,
    string? DoneDetail,
    string? DoneDetail2 = null,
    string? DoneDetail3 = null,
    IReadOnlyList<ExitStatus>? Exits = null,
    IReadOnlyList<GiftProxyEntry>? Proxies = null,
    GiftProxyImport? ProxyImport = null
)
{
    /// <summary>Calls the queue can make per minute: the owner's limit on every connection.</summary>
    public int CallsPerMinute => Math.Clamp(Settings.GiftRedeemPerMinute, 1, 60) * Math.Max(1, Exits?.Count ?? 1);
}

public sealed record CodeClaimsPageModel(
    CodeProgress Progress,
    string Status,
    IReadOnlyList<CodeClaimPlayer> Players,
    int Page,
    int PageSize
)
{
    public long Count => Status == "success" ? Progress.Success : Progress.Already;
    public bool HasNext => (long)Page * PageSize < Count;
}

/// <summary>
/// Owner-only auto-redeem: settings, run state, per-code progress, registered IDs, bulk registration of an alliance
/// roster and the scheduled roster sync. Every POST is audited by the global audit filter.
/// </summary>
[Route("admin/gift-redeem")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminGiftRedeemController(
    GiftRedeemService redeem,
    GiftCodePlayers players,
    GiftCodeRosterSync sync,
    IRedeemExits exits,
    RedeemProxyList proxyList,
    ISecretProtector protector,
    ISiteSettingsService settings,
    TimeProvider time
) : Controller
{
    public const int PlayersShown = 200;
    public const int ClaimsPageSize = 100;
    public const int MaxTags = 20;
    public const int MaxSyncAlliances = 20;
    /// <summary>The most text one import may carry.</summary>
    public const int MaxImportLength = 30_000;

    private static readonly char[] Separators = [',', ';', ' ', '\n', '\r', '\t'];

    private static readonly string[] DoneCodes =
    [
        "saved",
        "paused",
        "resumed",
        "player-paused",
        "player-resumed",
        "player-removed",
        "roster",
        "players-added",
        "sync-added",
        "sync-removed",
        "synced",
        "proxies-checked",
        "proxies-pruned",
        "proxy-removed",
        "proxies-cleared",
    ];

    private static readonly string[] ErrorCodes =
    [
        "missing",
        "alliance-invalid",
        "roster-failed",
        "players-missing",
        "players-too-many",
        "proxies-missing",
    ];
    private static readonly char[] IdSeparators = [',', ';', ' ', '\n', '\r', '\t'];

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, string? error, string? n, string? k, string? x, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(
            await PageAsync(
                GiftRedeemSettingsForm.From(s),
                s,
                ErrorCodes.Where(c => c == error).ToList(),
                DoneCodes.FirstOrDefault(c => c == done),
                Digits(n),
                ct,
                Digits(k),
                Digits(x)
            )
        );
    }

    [HttpGet("code/{codeId:long}/claims")]
    public async Task<IActionResult> Claims(long codeId, string? status, int page, CancellationToken ct)
    {
        if (codeId <= 0 || status is not ("success" or "already"))
            return BadRequest();
        var progress = await redeem.ProgressForCodeAsync(codeId, ct);
        if (progress is null)
            return NotFound();
        page = Math.Clamp(page, 1, 100_000);
        var playersForCode = await redeem.ClaimedPlayersAsync(codeId, status, (page - 1) * ClaimsPageSize, ClaimsPageSize, ct);
        return View("CodeClaims", new CodeClaimsPageModel(progress, status, playersForCode, page, ClaimsPageSize));
    }

    private static string? Digits(string? v) => v is { Length: <= 12 } && v.All(char.IsAsciiDigit) ? v : null;

    private async Task<AdminGiftRedeemPageModel> PageAsync(
        GiftRedeemSettingsForm form,
        SiteSettings s,
        IReadOnlyList<string> errors,
        string? done,
        string? detail,
        CancellationToken ct,
        string? detail2 = null,
        string? detail3 = null,
        GiftProxyImport? import = null
    )
    {
        var state = await redeem.StateAsync(ct);
        var (total, paused) = await players.CountsAsync(ct);
        return new AdminGiftRedeemPageModel(
            form,
            s,
            state,
            state.IsPaused(time.GetUtcNow().UtcDateTime),
            await redeem.ProgressAsync(ct),
            await redeem.PendingWorkAsync(ct),
            total,
            paused,
            await players.ListAsync(PlayersShown, ct),
            s.RecaptchaSecretProtected is not null,
            errors,
            done,
            detail,
            detail2,
            detail3,
            exits.Status(s),
            proxyList.Entries(s),
            import
        );
    }

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] GiftRedeemSettingsForm form, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        var errors = new List<string>();
        if (form.PerMinute is not (>= 1 and <= 60))
            errors.Add("PerMinute");
        if (form.MaxRetries is not (>= 0 and <= 10))
            errors.Add("Retries");
        if (form.RetryDelayMinutes is not (>= 1 and <= 1440))
            errors.Add("Delay");
        if (form.PauseAfterInvalid is not (>= 1 and <= 20))
            errors.Add("Invalid");
        if (form.SyncHours is not (>= 1 and <= 720))
            errors.Add("SyncHours");
        if (!Enum.TryParse<GiftRedeemAudience>(form.WhoMayRegister, ignoreCase: false, out var audience) || !Enum.IsDefined(audience))
            errors.Add("Audience");
        var leavers = current.GiftRedeemSyncLeavers; // a form without the field keeps the stored choice
        if (
            !string.IsNullOrEmpty(form.SyncLeavers)
            && (!Enum.TryParse(form.SyncLeavers, ignoreCase: false, out leavers) || !Enum.IsDefined(leavers))
        )
            errors.Add("Leavers");
        var tags = (form.AllianceTags ?? "")
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (tags.Count > MaxTags || tags.Any(t => t.Length > IdParsing.AllianceTagMaxLength))
            errors.Add("Tags");
        var endpoint = form.Endpoint?.Trim();
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            errors.Add("Endpoint");
        var signingKey = form.SigningKey?.Trim();
        if (string.IsNullOrEmpty(signingKey) || signingKey.Length > 100)
            errors.Add("SigningKey");
        // Forms without the proxy-check fields keep the stored values.
        var checkUrl = string.IsNullOrWhiteSpace(form.ProxyCheckUrl) ? current.GiftRedeemProxyCheckUrl : form.ProxyCheckUrl.Trim();
        if (!Uri.TryCreate(checkUrl, UriKind.Absolute, out var checkUri) || checkUri.Scheme is not ("https" or "http") || checkUrl.Length > 300)
            errors.Add("CheckUrl");
        var checkSeconds = form.ProxyCheckSeconds ?? current.GiftRedeemProxyCheckSeconds;
        if (checkSeconds is not (>= 3 and <= 60))
            errors.Add("CheckSeconds");

        var siteKey = string.IsNullOrWhiteSpace(form.RecaptchaSiteKey) ? null : form.RecaptchaSiteKey.Trim();
        var secret = string.IsNullOrWhiteSpace(form.RecaptchaSecret) ? null : form.RecaptchaSecret.Trim();
        if (siteKey is { Length: > 100 } || secret is { Length: > 100 })
            errors.Add("Recaptcha");
        var hasSecret = secret is not null || current.RecaptchaSecretProtected is not null;
        if (form.RecaptchaEnabled && (siteKey is null || !hasSecret))
            errors.Add("RecaptchaKeys");
        if (form.RecaptchaMinScore is not (>= 0 and <= 1))
            errors.Add("Score");
        var kind = Kingshot_Utils.Settings.RecaptchaKind.Checkbox; // a form without the field keeps the v2 checkbox
        if (
            !string.IsNullOrEmpty(form.RecaptchaKind)
            && (!Enum.TryParse(form.RecaptchaKind, ignoreCase: false, out kind) || !Enum.IsDefined(kind))
        )
            errors.Add("RecaptchaKind");

        if (errors.Count > 0)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            form.RecaptchaSecret = null; // never echoed back
            return View("Index", await PageAsync(form, current, errors, null, null, ct));
        }

        await settings.SaveAsync(
            current with
            {
                GiftRedeemEnabled = form.Enabled,
                GiftRedeemPerMinute = form.PerMinute!.Value,
                GiftRedeemMaxRetries = form.MaxRetries!.Value,
                GiftRedeemRetryDelayMinutes = form.RetryDelayMinutes!.Value,
                GiftRedeemPauseAfterInvalid = form.PauseAfterInvalid!.Value,
                GiftRedeemWhoMayRegister = audience,
                GiftRedeemAllianceTags = tags,
                GiftRedeemSyncHours = form.SyncHours!.Value,
                GiftRedeemSyncLeavers = leavers,
                GiftRedeemEndpoint = endpoint!,
                GiftRedeemSigningKey = signingKey!,
                GiftRedeemUseDirect = form.UseDirect,
                GiftRedeemProxyCheckUrl = checkUrl,
                GiftRedeemProxyCheckSeconds = checkSeconds,
                RecaptchaEnabled = form.RecaptchaEnabled,
                RecaptchaKind = kind,
                RecaptchaSiteKey = siteKey,
                RecaptchaSecretProtected = secret is null
                    ? current.RecaptchaSecretProtected
                    : protector.Protect(SecretPurposes.RecaptchaSecret, secret),
                RecaptchaMinScore = form.RecaptchaMinScore!.Value,
            },
            ct
        );
        return Redirect("/admin/gift-redeem?done=saved");
    }

    // ------------------------------------------------------------------ proxies --

    /// <summary>Checks every new proxy in the pasted text through to the check address and adds the ones that work.</summary>
    [HttpPost("proxies/import")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ImportProxies([FromForm] string? proxies, [FromForm] string? type, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(proxies) || proxies.Length > MaxImportLength)
            return Redirect("/admin/gift-redeem?error=proxies-missing#proxies");
        var scheme = RedeemProxy.Schemes.Contains(type ?? "") ? type! : "http";
        var report = await proxyList.ImportAsync(proxies.Replace("\r", "", StringComparison.Ordinal), scheme, ct);
        var s = await settings.GetAsync(ct);
        return View("Index", await PageAsync(GiftRedeemSettingsForm.From(s), s, [], null, null, ct, import: report));
    }

    [HttpPost("proxies/check")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CheckProxies(CancellationToken ct)
    {
        var (working, notWorking) = await proxyList.CheckAllAsync(ct);
        return Redirect(string.Create(CultureInfo.InvariantCulture, $"/admin/gift-redeem?done=proxies-checked&n={working}&k={notWorking}#proxies"));
    }

    /// <summary>Checks every proxy again and removes the ones that do not work.</summary>
    [HttpPost("proxies/prune")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PruneProxies(CancellationToken ct)
    {
        var (removed, kept) = await proxyList.RemoveNotWorkingAsync(ct);
        return Redirect(string.Create(CultureInfo.InvariantCulture, $"/admin/gift-redeem?done=proxies-pruned&n={removed}&k={kept}#proxies"));
    }

    [HttpPost("proxies/{id}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveProxy(string id, CancellationToken ct) =>
        id is { Length: 12 } && id.All(char.IsAsciiHexDigitLower) && await proxyList.RemoveAsync(id, ct)
            ? Redirect("/admin/gift-redeem?done=proxy-removed#proxies")
            : Redirect("/admin/gift-redeem?error=missing#proxies");

    [HttpPost("proxies/clear")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClearProxies(CancellationToken ct)
    {
        var removed = await proxyList.RemoveAllAsync(ct);
        return Redirect(string.Create(CultureInfo.InvariantCulture, $"/admin/gift-redeem?done=proxies-cleared&n={removed}#proxies"));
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
        return Redirect(
            string.Create(CultureInfo.InvariantCulture, $"/admin/gift-redeem?done=synced&n={totals.Added}&k={totals.Left}")
        );
    }

    private static bool TryAlliance(string? kid, string? tag, out int k, out string t)
    {
        t = tag?.Trim() ?? "";
        return IdParsing.TryParseKingdomId(kid, out k) && t.Length is > 0 and <= IdParsing.AllianceTagMaxLength && !t.Contains('/');
    }

    private RedirectResult Done(bool ok, string done) =>
        Redirect(ok ? "/admin/gift-redeem?done=" + done : "/admin/gift-redeem?error=missing");
}
