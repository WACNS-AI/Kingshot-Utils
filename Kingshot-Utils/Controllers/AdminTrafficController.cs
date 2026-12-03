using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>The filter form as typed; <see cref="Range"/> is 24h, 7d, 30d, 90d or custom (then From/To, yyyy-MM-dd).</summary>
public sealed class TrafficFilterForm
{
    public string? Range { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public string? Ip { get; set; }
    public string? Path { get; set; }
    public string? Status { get; set; }
    public string? Country { get; set; }
    public long? User { get; set; }
    public string? Bot { get; set; }
    public bool Static { get; set; }
    public string? Method { get; set; }
    public int Page { get; set; }

    /// <summary>Comma list of the ranked lists that are open (kind names, case-insensitive). Unknown names are ignored.</summary>
    public string? Open { get; set; }
}

public sealed record AdminTrafficPageModel(
    TrafficFilterForm Form,
    TrafficQuery Query,
    TrafficSummary Summary,
    TrafficRows Rows,
    IReadOnlyList<RouteLatency> Routes,
    SiteSettings Settings,
    string? Done,
    string? Error,
    bool Clamped,
    bool TooSlow,
    bool RoutesTooSlow
);

/// <summary>Owner-only traffic: totals, charts and the request log table, plus the request-log settings.</summary>
[Route("admin/traffic")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminTrafficController(TrafficStats stats, RequestLogWriter writer, ISiteSettingsService settings, TimeProvider time)
    : Controller
{
    public const int MaxRetentionDays = 3650;
    public static readonly string[] Ranges = ["24h", "7d", "30d", "90d", "custom"];

    /// <summary>At most this many list names are read from <c>open</c>.</summary>
    private const int MaxOpen = 8;

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] TrafficFilterForm form, string? done, string? error, CancellationToken ct)
    {
        await writer.FlushAsync(ct); // include the requests of the last couple of seconds
        var s = await settings.GetAsync(ct);
        var now = time.GetUtcNow().UtcDateTime;
        var query = ToQuery(form, now, s.TrafficMaxWindowDays, s.AdminListPageSize, out var clamped);
        var open = OpenKinds(form.Open);

        TrafficSummary summary;
        TrafficRows rows;
        var tooSlow = false;
        try
        {
            summary = await stats.SummaryAsync(query, open, ct);
            rows = await stats.RowsAsync(query, ct);
        }
        catch (TrafficTooSlowException)
        {
            tooSlow = true;
            summary = new TrafficSummary(
                new TrafficTotals(0, 0, 0, 0, 0, 0),
                [],
                query.ToUtc - query.FromUtc <= TrafficStats.HourlyUpTo,
                new Dictionary<TrafficTopKind, IReadOnlyList<TrafficTop>>(),
                now
            );
            rows = new TrafficRows([], 0, query.Page, query.Size);
        }

        // The route report has its own limit: when it runs too long, the rest of the page still shows and its fold says so.
        IReadOnlyList<RouteLatency> routes = [];
        var routesTooSlow = false;
        if (!tooSlow)
        {
            try
            {
                routes = await stats.RouteLatencyAsync(query, ct);
            }
            catch (TrafficTooSlowException)
            {
                routesTooSlow = true;
            }
        }

        return View(
            new AdminTrafficPageModel(
                form,
                query,
                summary,
                rows,
                routes,
                s,
                done == "saved" ? done : null,
                error is "range" or "routeRange" ? error : null,
                clamped,
                tooSlow,
                routesTooSlow
            )
        );
    }

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings(
        [FromForm] bool enabled,
        [FromForm] int? retentionDays,
        [FromForm] bool staticFiles,
        [FromForm] bool bots,
        [FromForm] bool owner,
        [FromForm] bool queryStrings,
        [FromForm] int? routeLatencyRows,
        [FromForm] int? routeLatencyMinSamples,
        CancellationToken ct
    )
    {
        if (retentionDays is not (>= 0 and <= MaxRetentionDays))
            return Redirect("/admin/traffic?error=range");
        if (
            routeLatencyRows is not (>= SiteSettings.MinRouteLatencyRows and <= SiteSettings.MaxRouteLatencyRows)
            || routeLatencyMinSamples is not (>= SiteSettings.MinRouteLatencyMinSamples and <= SiteSettings.MaxRouteLatencyMinSamples)
        )
            return Redirect("/admin/traffic?error=routeRange");
        var s = await settings.GetAsync(ct);
        await settings.SaveAsync(
            s with
            {
                RequestLogEnabled = enabled,
                RequestLogRetentionDays = retentionDays.Value,
                RequestLogStaticFiles = staticFiles,
                RequestLogBots = bots,
                RequestLogOwner = owner,
                RequestLogQueryStrings = queryStrings,
                RouteLatencyRows = routeLatencyRows.Value,
                RouteLatencyMinSamples = routeLatencyMinSamples.Value,
            },
            ct
        );
        return Redirect("/admin/traffic?done=saved");
    }

    /// <summary>
    /// The query for the filters. A range wider than <paramref name="maxWindowDays"/> is cut to that many calendar days
    /// ending on the range's last day. <paramref name="clamped"/> says so, and the form shows the resulting custom range.
    /// </summary>
    internal static TrafficQuery ToQuery(TrafficFilterForm f, DateTime nowUtc, int maxWindowDays, int pageSize, out bool clamped)
    {
        var range = Ranges.Contains(f.Range) ? f.Range! : "24h";
        f.Range = range;
        // Presets start from the beginning of the current minute, so every view in that minute asks for the same window
        // and shares its summary cache entries. The window ends one minute after that start, so rows logged during the
        // current minute stay inside it.
        var minute = nowUtc.AddTicks(-(nowUtc.Ticks % TimeSpan.TicksPerMinute));
        DateTime from,
            to = minute.AddMinutes(1);
        if (range == "custom" && AdminAuditController.Date(f.From) is { } d1)
        {
            from = d1;
            to = AdminAuditController.Date(f.To)?.AddDays(1) ?? to;
            if (to <= from)
                to = from.AddDays(1);
        }
        else
        {
            if (range == "custom")
                f.Range = range = "24h";
            from =
                minute
                - range switch
                {
                    "7d" => TimeSpan.FromDays(7),
                    "30d" => TimeSpan.FromDays(30),
                    "90d" => TimeSpan.FromDays(90),
                    _ => TimeSpan.FromHours(24),
                };
        }

        // A preset is measured to the start of this minute (the one-minute pad is not part of the range); a custom range
        // to its end date.
        var span = range == "custom" ? to - from : minute - from;
        var max = TimeSpan.FromDays(maxWindowDays);
        clamped = span > max;
        if (clamped)
        {
            // Align both bounds with the date-only custom form so follow-up links run the same query.
            var lastDay = to.AddTicks(-1).Date;
            to = lastDay.AddDays(1);
            from = to - max;
            f.Range = "custom";
            f.From = from.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            f.To = lastDay.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        bool? bot = f.Bot switch
        {
            "yes" => true,
            "no" => false,
            _ => null,
        };
        return new TrafficQuery(
            from,
            to,
            Clean(f.Ip, 45),
            Clean(f.Path, 200),
            Clean(f.Status, 3),
            Clean(f.Country, 2),
            f.User,
            bot,
            f.Static,
            Clean(f.Method, 10),
            Math.Max(1, f.Page)
        )
        {
            Size = pageSize,
        };
    }

    /// <summary>The ranked lists named in <paramref name="open"/> (comma list, case-insensitive; unknown names ignored; at most eight names read).</summary>
    public static IReadOnlySet<TrafficTopKind> OpenKinds(string? open)
    {
        var set = new HashSet<TrafficTopKind>();
        if (string.IsNullOrWhiteSpace(open))
            return set;
        var kinds = Enum.GetValues<TrafficTopKind>();
        foreach (var part in open.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Take(MaxOpen))
        foreach (var kind in kinds)
            if (kind.ToString().Equals(part, StringComparison.OrdinalIgnoreCase))
                set.Add(kind);
        return set;
    }

    /// <summary>The <c>open</c> value for a set of lists: lower-case names in enum order (<c>paths,countries</c>).</summary>
    public static string OpenParam(IReadOnlySet<TrafficTopKind> kinds) =>
        string.Join(',', Enum.GetValues<TrafficTopKind>().Where(kinds.Contains).Select(k => k.ToString().ToLowerInvariant()));

    private static string? Clean(string? s, int max)
    {
        s = s?.Trim();
        if (string.IsNullOrEmpty(s))
            return null;
        return s.Length <= max ? s : s[..max];
    }

    /// <summary>The current filters as a query string, with <paramref name="overrides"/> applied (null removes a key).</summary>
    public static string Url(TrafficFilterForm f, params (string Key, string? Value)[] overrides)
    {
        var map = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["range"] = f.Range,
            ["from"] = f.Range == "custom" ? f.From : null,
            ["to"] = f.Range == "custom" ? f.To : null,
            ["ip"] = f.Ip,
            ["path"] = f.Path,
            ["status"] = f.Status,
            ["country"] = f.Country,
            ["user"] = f.User?.ToString(CultureInfo.InvariantCulture),
            ["bot"] = f.Bot,
            ["static"] = f.Static ? "true" : null,
            ["method"] = f.Method,
            ["open"] = f.Open,
        };
        foreach (var (k, v) in overrides)
            map[k] = v;
        return "/admin/traffic?"
            + string.Join(
                '&',
                map.Where(kv => !string.IsNullOrEmpty(kv.Value)).Select(kv => kv.Key + "=" + Uri.EscapeDataString(kv.Value!))
            );
    }
}
