using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

public sealed record AdminErrorsPageModel(
    IReadOnlyList<ErrorEntry> Rows,
    int Total,
    int Page,
    string? Ref,
    string? Text,
    int RetentionDays,
    string? Done,
    string? Error
)
{
    public int Pages => Math.Max(1, (Total + ErrorLog.PageSize - 1) / ErrorLog.PageSize);
}

public sealed record AdminLogsPageModel(
    IReadOnlyList<AppLogEntry> Rows,
    int Total,
    int Page,
    string? Level,
    string? Category,
    string? Ref,
    string? Text,
    int RetentionDays,
    string MinLevel,
    string? Done,
    string? Error
)
{
    public int Pages => Math.Max(1, (Total + AppLogStore.PageSize - 1) / AppLogStore.PageSize);
}

/// <summary>One thing recorded under a trace: a request, an error, a log line or an audit row.</summary>
public sealed record TraceItem(DateTime Utc, string Kind, string Title, string? Detail, string? Link);

public sealed record AdminTracePageModel(string TraceId, IReadOnlyList<TraceItem> Items);

/// <summary>Owner-only diagnostics: recorded errors, the database log, and everything recorded under one trace id.</summary>
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed partial class AdminDiagnosticsController(
    ErrorLog errors,
    AppLogStore logs,
    TrafficStats traffic,
    AuditLog audit,
    ISiteSettingsService settings,
    SiteRequestLog siteRequests
) : Controller
{
    public const int MaxRetentionDays = 3650;
    public static readonly string[] Levels = ["Information", "Warning", "Error"];

    [GeneratedRegex("^[0-9a-f]{32}$")]
    private static partial Regex TraceIdPattern();

    [HttpGet("admin/errors")]
    public async Task<IActionResult> Errors([FromQuery(Name = "ref")] string? reference, string? q, int page, string? done, string? error, CancellationToken ct)
    {
        reference = Hex(reference);
        q = Trim(q, 200);
        page = Math.Max(1, page);
        var (rows, total) = await errors.SearchAsync(reference, q, page, ct);
        var s = await settings.GetAsync(ct);
        return View(
            new AdminErrorsPageModel(rows, total, page, reference, q, s.ErrorLogRetentionDays, done == "saved" ? done : null, error == "range" ? error : null)
        );
    }

    [HttpGet("admin/errors/{id:long}")]
    public async Task<IActionResult> Error(long id, CancellationToken ct) =>
        await errors.GetAsync(id, ct) is { } entry ? View(entry) : NotFound();

    [HttpPost("admin/errors/settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveErrorSettings([FromForm] int? retentionDays, CancellationToken ct)
    {
        if (retentionDays is not (>= 0 and <= MaxRetentionDays))
            return Redirect("/admin/errors?error=range");
        var s = await settings.GetAsync(ct);
        await settings.SaveAsync(s with { ErrorLogRetentionDays = retentionDays.Value }, ct);
        return Redirect("/admin/errors?done=saved");
    }

    [HttpGet("admin/logs")]
    public async Task<IActionResult> Logs(
        string? level,
        string? category,
        [FromQuery(Name = "ref")] string? reference,
        string? q,
        int page,
        string? done,
        string? error,
        CancellationToken ct
    )
    {
        level = Levels.FirstOrDefault(l => string.Equals(l, level, StringComparison.OrdinalIgnoreCase));
        category = Trim(category, 200);
        reference = Hex(reference);
        q = Trim(q, 200);
        page = Math.Max(1, page);
        var (rows, total) = await logs.SearchAsync(level, category, reference, q, page, ct);
        var s = await settings.GetAsync(ct);
        return View(
            new AdminLogsPageModel(
                rows,
                total,
                page,
                level,
                category,
                reference,
                q,
                s.AppLogRetentionDays,
                s.AppLogMinLevel,
                done == "saved" ? done : null,
                error == "range" ? error : null
            )
        );
    }

    [HttpPost("admin/logs/settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveLogSettings([FromForm] int? retentionDays, [FromForm] string? level, CancellationToken ct)
    {
        var chosen = Levels.FirstOrDefault(l => string.Equals(l, level, StringComparison.OrdinalIgnoreCase));
        if (retentionDays is not (>= 0 and <= MaxRetentionDays) || chosen is null)
            return Redirect("/admin/logs?error=range");
        var s = await settings.GetAsync(ct);
        await settings.SaveAsync(s with { AppLogRetentionDays = retentionDays.Value, AppLogMinLevel = chosen }, ct);
        return Redirect("/admin/logs?done=saved");
    }

    [HttpGet("admin/trace/{traceId}")]
    public async Task<IActionResult> Trace(string traceId, CancellationToken ct)
    {
        traceId = traceId.Trim().ToLowerInvariant();
        if (!TraceIdPattern().IsMatch(traceId))
            return NotFound();

        var items = new List<TraceItem>();
        foreach (var r in await traffic.ForTraceAsync(traceId, ct))
            items.Add(new TraceItem(r.Utc, "request", $"{r.Method} {r.Path}{r.Query} → {r.Status}", $"{r.DurationMs} ms · {r.Ip}", null));
        foreach (var e in await errors.ForTraceAsync(traceId, ct))
            items.Add(new TraceItem(e.Utc, "error", e.ExceptionType, e.Message, $"/admin/errors/{e.Id}"));
        foreach (var l in await logs.ForTraceAsync(traceId, ct))
            items.Add(new TraceItem(l.Utc, "log", $"{l.Level} · {l.Category}", l.Message, null));
        foreach (var w in await siteRequests.ForTraceAsync(traceId, ct))
            items.Add(new TraceItem(w.Utc, "website", $"{w.Method} {w.Url} → {w.StatusCode?.ToString() ?? w.Outcome}", $"{w.Outcome} · {w.DurationMs} ms", $"/admin/site-log/{w.Id}"));
        foreach (var a in await audit.ForTraceAsync(traceId, ct))
            items.Add(new TraceItem(a.Utc, "audit", a.Action, $"{a.ActorName} · {a.Outcome}", null));

        return View(new AdminTracePageModel(traceId, items.OrderBy(i => i.Utc).ToList()));
    }

    /// <summary>A trace-id prefix: hex only, lower case, at most 32 characters; anything else is no filter.</summary>
    private static string? Hex(string? s)
    {
        s = s?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(s) || s.Length > 32 || s.Any(c => !Uri.IsHexDigit(c)))
            return null;
        return s;
    }

    private static string? Trim(string? s, int max)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s))
            return null;
        return s.Length <= max ? s : s[..max];
    }
}
