using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Diagnostics;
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
    public int? ParallelCalls { get; set; }
    public int? ProxyMaxRestMinutes { get; set; }
    public int? PauseAfterInvalid { get; set; }
    public string? WhoMayRegister { get; set; }
    public string? AllianceTags { get; set; }
    public int? SyncHours { get; set; }

    /// <summary>Null when the form does not carry the field (an older page): the stored choice stays.</summary>
    public bool? RosterSyncPaused { get; set; }

    public string? SyncLeavers { get; set; }
    public string? Endpoint { get; set; }
    public string? SigningKey { get; set; }

    public bool UseDirect { get; set; }
    public string? ProxyCheckUrl { get; set; }
    public int? ProxyCheckSeconds { get; set; }
    public int? ProxyCheckParallel { get; set; }
    public int? ProxyMax { get; set; }
    public int? ProxySourceSeconds { get; set; }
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
            ParallelCalls = s.GiftRedeemParallelCalls,
            ProxyMaxRestMinutes = s.GiftRedeemProxyMaxRestMinutes,
            PauseAfterInvalid = s.GiftRedeemPauseAfterInvalid,
            WhoMayRegister = s.GiftRedeemWhoMayRegister.ToString(),
            AllianceTags = string.Join(", ", s.GiftRedeemAllianceTags),
            SyncHours = s.GiftRedeemSyncHours,
            RosterSyncPaused = s.RosterSyncPaused,
            SyncLeavers = s.GiftRedeemSyncLeavers.ToString(),
            Endpoint = s.GiftRedeemEndpoint,
            SigningKey = s.GiftRedeemSigningKey,
            UseDirect = s.GiftRedeemUseDirect,
            ProxyCheckUrl = s.GiftRedeemProxyCheckUrl,
            ProxyCheckSeconds = s.GiftRedeemProxyCheckSeconds,
            ProxyCheckParallel = s.GiftRedeemProxyCheckParallel,
            ProxyMax = s.GiftRedeemProxyMax,
            ProxySourceSeconds = s.GiftRedeemProxySourceSeconds,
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
    ProxyTaskStatus? ProxyTask = null,
    PlayerListFilter? PlayerFilter = null,
    long PlayerMatches = 0,
    ProxyListFilter? ProxyFilter = null,
    IReadOnlyList<GiftProxyEntry>? ProxiesShown = null,
    int CallsPerMinute = 1
)
{
    public PlayerListFilter PlayerList => PlayerFilter ?? PlayerListFilter.None;
    public ProxyListFilter ProxyList => ProxyFilter ?? ProxyListFilter.None;

    /// <summary>Pages of the filtered registered-ID list.</summary>
    public int PlayerPages =>
        (int)Math.Max(1, (PlayerMatches + AdminGiftRedeemController.PlayersPageSize - 1) / AdminGiftRedeemController.PlayersPageSize);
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
    RedeemProxyTasks proxyTasks,
    ISecretProtector protector,
    ISiteSettingsService settings,
    TimeProvider time
) : Controller
{
    public const int PlayersPageSize = 100;
    public const int ClaimsPageSize = 100;
    public const int MaxTags = 20;
    public const int MaxSyncAlliances = 20;

    /// <summary>The most text (pasted plus uploaded) one import may carry: tens of thousands of proxies.</summary>
    public const int MaxImportBytes = 4 * 1024 * 1024;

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
        "proxies-started",
    ];

    private static readonly string[] ErrorCodes =
    [
        "missing",
        "alliance-invalid",
        "roster-failed",
        "players-missing",
        "players-too-many",
        "proxies-missing",
        "proxies-too-big",
        "proxies-file",
        "proxies-busy",
        "proxies-url",
    ];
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
        string? pp,
        string? xq,
        string? xs,
        string? xt,
        CancellationToken ct
    )
    {
        var s = await settings.GetAsync(ct);
        return View(
            await PageAsync(
                GiftRedeemSettingsForm.From(s),
                s,
                ErrorCodes.Where(c => c == error).ToList(),
                done == "proxies-started" && !proxyTasks.Running ? null : DoneCodes.FirstOrDefault(c => c == done),
                Digits(n),
                ct,
                Digits(k),
                Digits(x),
                PlayerListFilter.From(pq, ps, psrc, pp),
                ProxyListFilter.From(xq, xs, xt)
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
        PlayerListFilter? playerFilter = null,
        ProxyListFilter? proxyFilter = null
    )
    {
        var state = await redeem.StateAsync(ct);
        var (total, paused) = await players.CountsAsync(ct);
        playerFilter ??= PlayerListFilter.None;
        proxyFilter ??= ProxyListFilter.None;
        var (shown, matches) = await players.SearchAsync(
            playerFilter.Q,
            playerFilter.Paused,
            playerFilter.Source,
            playerFilter.Page,
            PlayersPageSize,
            ct
        );
        var proxies = proxyList.Entries(s);
        return new AdminGiftRedeemPageModel(
            form,
            s,
            state,
            state.IsPaused(time.GetUtcNow().UtcDateTime),
            await redeem.ProgressAsync(ct),
            await redeem.PendingWorkAsync(ct),
            total,
            paused,
            shown,
            s.RecaptchaSecretProtected is not null,
            errors,
            done,
            detail,
            detail2,
            detail3,
            exits.Status(s),
            proxies,
            proxyTasks.Status,
            playerFilter,
            matches,
            proxyFilter,
            proxyFilter.Apply(proxies),
            RedeemEstimate.CallsPerMinute(exits.ReadyCount(s), s.GiftRedeemPerMinute, RedeemLimits.Parallel(s), exits.AverageCallSeconds())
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
        // Forms without the two concurrency fields keep the stored values.
        var parallelCalls = form.ParallelCalls ?? current.GiftRedeemParallelCalls;
        if (parallelCalls is not (>= RedeemLimits.ParallelMin and <= RedeemLimits.ParallelMax))
            errors.Add("ParallelCalls");
        var proxyMaxRest = form.ProxyMaxRestMinutes ?? current.GiftRedeemProxyMaxRestMinutes;
        if (proxyMaxRest is not (>= RedeemLimits.MaxRestMin and <= RedeemLimits.MaxRestMax))
            errors.Add("MaxRest");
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
        if (
            !Uri.TryCreate(checkUrl, UriKind.Absolute, out var checkUri)
            || checkUri.Scheme is not ("https" or "http")
            || checkUrl.Length > 300
        )
            errors.Add("CheckUrl");
        var checkSeconds = form.ProxyCheckSeconds ?? current.GiftRedeemProxyCheckSeconds;
        if (checkSeconds is not (>= 3 and <= 60))
            errors.Add("CheckSeconds");
        var checkParallel = form.ProxyCheckParallel ?? current.GiftRedeemProxyCheckParallel;
        if (checkParallel is not (>= 1 and <= RedeemProxyList.MaxParallelLimit))
            errors.Add("CheckParallel");
        var proxyMax = form.ProxyMax ?? current.GiftRedeemProxyMax;
        if (proxyMax is not (>= 1 and <= RedeemProxyList.MaxProxiesLimit))
            errors.Add("ProxyMax");
        var sourceSeconds = form.ProxySourceSeconds ?? current.GiftRedeemProxySourceSeconds;
        if (sourceSeconds is not (>= 3 and <= 120))
            errors.Add("SourceSeconds");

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
                GiftRedeemParallelCalls = parallelCalls,
                GiftRedeemProxyMaxRestMinutes = proxyMaxRest,
                GiftRedeemPauseAfterInvalid = form.PauseAfterInvalid!.Value,
                GiftRedeemWhoMayRegister = audience,
                GiftRedeemAllianceTags = tags,
                GiftRedeemSyncHours = form.SyncHours!.Value,
                RosterSyncPaused = form.RosterSyncPaused ?? current.RosterSyncPaused,
                GiftRedeemSyncLeavers = leavers,
                GiftRedeemEndpoint = endpoint!,
                GiftRedeemSigningKey = signingKey!,
                GiftRedeemUseDirect = form.UseDirect,
                GiftRedeemProxyCheckUrl = checkUrl,
                GiftRedeemProxyCheckSeconds = checkSeconds,
                GiftRedeemProxyCheckParallel = checkParallel,
                GiftRedeemProxyMax = proxyMax,
                GiftRedeemProxySourceSeconds = sourceSeconds,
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

    /// <summary>
    /// Starts checking every new proxy in the pasted text, the uploaded file (a list or a CSV table) and the lists at the
    /// given addresses, and adding the ones that work. The downloads and checks run in the background; the page shows
    /// their progress and then the report. The addresses are kept for the next import.
    /// </summary>
    [HttpPost("proxies/import")]
    [ValidateAntiForgeryToken]
    [RequestDeadline(DeadlineKind.Long)]
    [RequestSizeLimit(MaxImportBytes + 1024 * 1024)]
    [RequestFormLimits(ValueLengthLimit = MaxImportBytes, MultipartBodyLengthLimit = MaxImportBytes + 1024 * 1024)]
    public async Task<IActionResult> ImportProxies(
        [FromForm] string? proxies,
        [FromForm] string? type,
        [FromForm] string? urls,
        IFormFile? file,
        CancellationToken ct
    )
    {
        if (proxyTasks.Running)
            return Redirect("/admin/gift-redeem?error=proxies-busy#proxies");
        // Each source is read on its own, so a CSV header is found on the first line of the file or the pasted text.
        var texts = new List<string>(2);
        if (file is { Length: > 0 })
        {
            if (file.Length > MaxImportBytes)
                return Redirect("/admin/gift-redeem?error=proxies-too-big#proxies");
            using var reader = new StreamReader(file.OpenReadStream(), detectEncodingFromByteOrderMarks: true);
            var fileText = await reader.ReadToEndAsync(ct);
            if (fileText.Contains('\0', StringComparison.Ordinal))
                return Redirect("/admin/gift-redeem?error=proxies-file#proxies");
            if (!string.IsNullOrWhiteSpace(fileText))
                texts.Add(fileText.Replace("\r", "", StringComparison.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(proxies))
            texts.Add(proxies.Replace("\r", "", StringComparison.Ordinal));

        if (!RedeemProxySources.TryParseUrls(urls, out var sourceUrls))
            return Redirect("/admin/gift-redeem?error=proxies-url#proxies");
        if (texts.Count == 0 && sourceUrls.Count == 0)
            return Redirect("/admin/gift-redeem?error=proxies-missing#proxies");
        var length = texts.Sum(t => t.Length);
        if (length > MaxImportBytes)
            return Redirect("/admin/gift-redeem?error=proxies-too-big#proxies");

        // The addresses are kept, so the next import can download the same lists again.
        var current = await settings.GetAsync(ct);
        if (!current.GiftRedeemProxySources.SequenceEqual(sourceUrls, StringComparer.Ordinal))
            await settings.SaveAsync(current with { GiftRedeemProxySources = sourceUrls }, ct);
        var scheme = RedeemProxy.Schemes.Contains(type ?? "") ? type! : "http";
        return proxyTasks.TryStartImport(texts, scheme, sourceUrls, MaxImportBytes - length)
            ? Redirect("/admin/gift-redeem?done=proxies-started#proxies")
            : Redirect("/admin/gift-redeem?error=proxies-busy#proxies");
    }

    /// <summary>Starts checking every stored proxy in the background.</summary>
    [HttpPost("proxies/check")]
    [ValidateAntiForgeryToken]
    public IActionResult CheckProxies() =>
        proxyTasks.TryStartCheck()
            ? Redirect("/admin/gift-redeem?done=proxies-started#proxies")
            : Redirect("/admin/gift-redeem?error=proxies-busy#proxies");

    /// <summary>Starts checking every proxy again and removing the ones that do not work, in the background.</summary>
    [HttpPost("proxies/prune")]
    [ValidateAntiForgeryToken]
    public IActionResult PruneProxies() =>
        proxyTasks.TryStartPrune()
            ? Redirect("/admin/gift-redeem?done=proxies-started#proxies")
            : Redirect("/admin/gift-redeem?error=proxies-busy#proxies");

    /// <summary>Stops the proxy run going now; an import keeps the working proxies it found.</summary>
    [HttpPost("proxies/stop")]
    [ValidateAntiForgeryToken]
    public IActionResult StopProxies()
    {
        proxyTasks.Stop();
        return Redirect("/admin/gift-redeem#proxies");
    }

    /// <summary>Hides the last proxy run's report.</summary>
    [HttpPost("proxies/dismiss")]
    [ValidateAntiForgeryToken]
    public IActionResult DismissProxies()
    {
        proxyTasks.Dismiss();
        return Redirect("/admin/gift-redeem#proxies");
    }

    /// <summary>The proxy run's progress, polled by the page while it runs.</summary>
    [HttpGet("proxies/status")]
    public IActionResult ProxyStatus()
    {
        var t = proxyTasks.Status;
        return Json(
            new
            {
                state = t is null ? "idle"
                : t.Running ? "running"
                : "done",
                kind = t?.Kind,
                processed = t?.Done ?? 0,
                total = t?.Total ?? 0,
            }
        );
    }

    [HttpPost("proxies/{id}/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveProxy(string id, CancellationToken ct)
    {
        if (proxyTasks.Running)
            return Redirect("/admin/gift-redeem?error=proxies-busy#proxies");
        return id is { Length: 12 } && id.All(char.IsAsciiHexDigitLower) && await proxyList.RemoveAsync(id, ct)
            ? Redirect("/admin/gift-redeem?done=proxy-removed#proxies")
            : Redirect("/admin/gift-redeem?error=missing#proxies");
    }

    [HttpPost("proxies/clear")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ClearProxies(CancellationToken ct)
    {
        if (proxyTasks.Running)
            return Redirect("/admin/gift-redeem?error=proxies-busy#proxies");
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
