using Kingshot_Utils.Admin;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

public sealed record AdminSiteLogPageModel(
    IReadOnlyList<SiteRequest> Rows,
    int Total,
    int Page,
    SiteRequestFilter Filter,
    IReadOnlyList<SiteOutcomeCount> Last24Hours,
    bool Enabled,
    int RetentionDays,
    int BodyChars,
    string? Done,
    string? Error
)
{
    public int Pages => Math.Max(1, (Total + SiteRequestLog.PageSize - 1) / SiteRequestLog.PageSize);
}

/// <summary>Owner-only: every request the MightPulse website reader made, and the settings of that log.</summary>
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminSiteLogController(SiteRequestLog log, ISiteSettingsService settings, TimeProvider time) : Controller
{
    public const int MaxRetentionDays = 3650;
    public static readonly IReadOnlyList<string> Steps = [SiteRequestStep.Robots, SiteRequestStep.Search, SiteRequestStep.Read];

    public static readonly IReadOnlyList<string> Sources =
    [
        ApiCallSource.Visitor,
        ApiCallSource.RefreshButton,
        ApiCallSource.AutoRefresh,
        ApiCallSource.HomeJob,
        ApiCallSource.Crawler,
        ApiCallSource.Admin,
        ApiCallSource.SnapshotJob,
    ];

    [HttpGet("admin/site-log")]
    public async Task<IActionResult> Index(
        string? outcome,
        int? code,
        string? step,
        string? source,
        string? q,
        [FromQuery(Name = "ref")] string? reference,
        bool failed,
        int page,
        string? done,
        string? error,
        CancellationToken ct
    )
    {
        var filter = new SiteRequestFilter(
            KnownOutcome(outcome),
            code is >= 100 and <= 599 ? code : null,
            Steps.FirstOrDefault(s => s == step),
            Sources.FirstOrDefault(s => s == source),
            Trim(q, 200),
            Hex(reference),
            failed
        );
        page = Math.Max(1, page);
        var (rows, total) = await log.SearchAsync(filter, page, ct);
        var last24 = await log.OutcomesSinceAsync(time.GetUtcNow().UtcDateTime.AddHours(-24), ct);
        var s = await settings.GetAsync(ct);
        return View(
            new AdminSiteLogPageModel(
                rows,
                total,
                page,
                filter,
                last24,
                s.SiteRequestLogEnabled,
                s.SiteRequestLogRetentionDays,
                s.SiteRequestLogBodyChars,
                done == "saved" ? done : null,
                error == "range" ? error : null
            )
        );
    }

    [HttpGet("admin/site-log/{id:long}")]
    public async Task<IActionResult> Detail(long id, CancellationToken ct) => await log.GetAsync(id, ct) is { } r ? View(r) : NotFound();

    [HttpPost("admin/site-log/settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings(
        [FromForm] bool enabled,
        [FromForm] int? retentionDays,
        [FromForm] int? bodyChars,
        CancellationToken ct
    )
    {
        if (retentionDays is not (>= 0 and <= MaxRetentionDays) || bodyChars is not (>= 0 and <= SiteRequestLog.MaxBodyChars))
            return Redirect("/admin/site-log?error=range");
        var s = await settings.GetAsync(ct);
        await settings.SaveAsync(
            s with
            {
                SiteRequestLogEnabled = enabled,
                SiteRequestLogRetentionDays = retentionDays.Value,
                SiteRequestLogBodyChars = bodyChars.Value,
            },
            ct
        );
        return Redirect("/admin/site-log?done=saved");
    }

    /// <summary>A listed outcome, or an HTTP failure such as <c>site_http_403</c>; anything else is no filter.</summary>
    private static string? KnownOutcome(string? outcome) =>
        SiteOutcome.Listed.FirstOrDefault(o => o == outcome)
        ?? (
            outcome is { Length: 13 } o && o.StartsWith("site_http_", StringComparison.Ordinal) && o[10..].All(char.IsAsciiDigit) ? o : null
        );

    /// <summary>A trace-id prefix: hex only, lower case, at most 32 characters; anything else is no filter.</summary>
    private static string? Hex(string? s)
    {
        s = s?.Trim().ToLowerInvariant();
        return string.IsNullOrEmpty(s) || s.Length > 32 || s.Any(c => !Uri.IsHexDigit(c)) ? null : s;
    }

    private static string? Trim(string? s, int max)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s))
            return null;
        return s.Length <= max ? s : s[..max];
    }
}
