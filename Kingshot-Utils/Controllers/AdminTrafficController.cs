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
}

public sealed record AdminTrafficPageModel(
    TrafficFilterForm Form,
    TrafficQuery Query,
    TrafficSummary Summary,
    TrafficRows Rows,
    SiteSettings Settings,
    string? Done,
    string? Error
);

/// <summary>Owner-only traffic: totals, charts and the request log table, plus the request-log settings.</summary>
[Route("admin/traffic")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminTrafficController(TrafficStats stats, RequestLogWriter writer, ISiteSettingsService settings, TimeProvider time)
    : Controller
{
    public const int MaxRetentionDays = 3650;
    public static readonly string[] Ranges = ["24h", "7d", "30d", "90d", "custom"];

    // Until the page loads its lists on demand, every top list is requested.
    private static readonly IReadOnlySet<TrafficTopKind> AllTops = new HashSet<TrafficTopKind>(Enum.GetValues<TrafficTopKind>());

    [HttpGet("")]
    public async Task<IActionResult> Index([FromQuery] TrafficFilterForm form, string? done, string? error, CancellationToken ct)
    {
        await writer.FlushAsync(ct); // include the requests of the last couple of seconds
        var query = ToQuery(form, time.GetUtcNow().UtcDateTime);
        var summary = await stats.SummaryAsync(query, AllTops, ct);
        var rows = await stats.RowsAsync(query, ct);
        return View(
            new AdminTrafficPageModel(
                form,
                query,
                summary,
                rows,
                await settings.GetAsync(ct),
                done == "saved" ? done : null,
                error == "range" ? error : null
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
        CancellationToken ct
    )
    {
        if (retentionDays is not (>= 0 and <= MaxRetentionDays))
            return Redirect("/admin/traffic?error=range");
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
            },
            ct
        );
        return Redirect("/admin/traffic?done=saved");
    }

    internal static TrafficQuery ToQuery(TrafficFilterForm f, DateTime nowUtc)
    {
        var range = Ranges.Contains(f.Range) ? f.Range! : "24h";
        f.Range = range;
        DateTime from,
            to = nowUtc.AddSeconds(1);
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
                nowUtc
                - range switch
                {
                    "7d" => TimeSpan.FromDays(7),
                    "30d" => TimeSpan.FromDays(30),
                    "90d" => TimeSpan.FromDays(90),
                    _ => TimeSpan.FromHours(24),
                };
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
        );
    }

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
