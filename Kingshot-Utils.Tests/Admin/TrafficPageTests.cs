using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Features.AdminSite.Controllers;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>The Admin → Traffic page: windowed, lazy folds, paged rows, too-slow notice.</summary>
public class TrafficPageTests
{
    private static readonly Regex RowMarker = new(@"\sdata-traffic-row(\s|>)");

    /// <summary>
    /// Writes <paramref name="count"/> rows of <c>/page/N</c>. The writer is flushed first so requests already made
    /// (the owner's sign-in, say) are not counted with them.
    /// </summary>
    private static async Task Seed(SiteFactory f, int count, DateTime now)
    {
        var writer = f.Services.GetRequiredService<RequestLogWriter>();
        await writer.FlushAsync();
        for (var i = 0; i < count; i++)
            writer.TryWrite(
                new RequestLogEntry(
                    now.AddSeconds(-i - 1),
                    "GET",
                    $"/page/{i % 7}",
                    null,
                    200,
                    5,
                    $"203.0.113.{i % 250}",
                    null,
                    null,
                    null,
                    "Mozilla/5.0 (Windows NT 10.0; Win64; x64) Chrome/131.0.0.0 Safari/537.36",
                    "desktop",
                    "Windows",
                    "Chrome",
                    false,
                    false,
                    null,
                    false,
                    null
                )
            );
        await writer.FlushAsync();
    }

    private static async Task SaveSettings(SiteFactory f, Func<SiteSettings, SiteSettings> change)
    {
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    [Fact]
    public async Task Default_view_runs_two_summary_queries_and_shows_one_page()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddSingleton<IMySqlDb>(sp => new CountingDb(new MySqlDb(sp.GetRequiredService<DbOptions>())))
        );
        await SaveSettings(f, s => s with { AdminListPageSize = 25 });
        var admin = await AdminSession.SignedInAsync(f);
        await Seed(f, 120, DateTime.UtcNow);
        var counting = (CountingDb)f.Services.GetRequiredService<IMySqlDb>();

        // Anonymous sign-in requests are logged asynchronously, after their responses, so a few can land after the seed
        // flush and inflate an unfiltered total. The path filter keeps only the seeded /page/N rows; it is still the
        // default view otherwise (same queries, same paging, same folds).
        var before = counting.TrafficQueries;
        var res = await admin.GetAsync("/admin/traffic?path=%2Fpage%2F");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(25, RowMarker.Matches(html).Count);
        Assert.Contains("data-traffic-total=\"120\"", html);
        Assert.Contains("k-pager", html);
        Assert.Equal(9, Regex.Matches(html, "<details id=\"traffic-(list-[a-z]+|routes)\" class=\"k-fold\"").Count); // the eight ranked lists and Slowest routes
        Assert.DoesNotMatch("<details id=\"traffic-(list-[a-z]+|routes)\" class=\"k-fold\" open", html); // the ranked lists and Slowest routes start closed
        Assert.DoesNotContain("class=\"k-adm-rank-row\"", html);
        Assert.Contains("Show this list", html);
        Assert.Contains("Summary as of ", html);
        // totals + series (2), route report (1), count + ids + rows (3): no top list is queried while every fold is closed.
        Assert.Equal(6, counting.TrafficQueries - before);
    }

    [Fact]
    public async Task Repeat_view_in_the_same_minute_runs_no_summary_queries()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 23, 12, 0, 5, TimeSpan.Zero));
        using var f = new SiteFactory().ConfigureTestServices(s =>
        {
            s.AddSingleton<TimeProvider>(clock);
            s.AddSingleton<IMySqlDb>(sp => new CountingDb(new MySqlDb(sp.GetRequiredService<DbOptions>())));
        });
        await SaveSettings(f, s => s with { AdminListPageSize = 25, SummaryCacheSeconds = 60 });
        var admin = await AdminSession.SignedInAsync(f);
        await Seed(f, 120, clock.GetUtcNow().UtcDateTime);
        var counting = (CountingDb)f.Services.GetRequiredService<IMySqlDb>();

        // The same preset, twenty seconds apart but inside one minute: the summary (totals, series) and the route report
        // are cached and run no queries the second time; the rows (count, ids, rows) still run.
        var before = counting.TrafficQueries;
        await admin.GetAsync("/admin/traffic?range=24h&path=%2Fpage%2F");
        Assert.Equal(6, counting.TrafficQueries - before);

        clock.Advance(TimeSpan.FromSeconds(20));
        before = counting.TrafficQueries;
        var res = await admin.GetAsync("/admin/traffic?range=24h&path=%2Fpage%2F");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-traffic-total=\"120\"", html);
        Assert.Equal(3, counting.TrafficQueries - before);
    }

    [Fact]
    public void Preset_window_is_the_same_for_every_second_of_a_minute()
    {
        var first = new DateTime(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);
        var last = new DateTime(2026, 11, 23, 12, 0, 59, DateTimeKind.Utc);

        var a = AdminTrafficController.ToQuery(new TrafficFilterForm { Range = "24h" }, first, 30, 25, out _);
        var b = AdminTrafficController.ToQuery(new TrafficFilterForm { Range = "24h" }, last, 30, 25, out _);

        Assert.Equal(a.FromUtc, b.FromUtc);
        Assert.Equal(a.ToUtc, b.ToUtc);
        // A row logged at 12:00:59 is inside the window.
        Assert.True(b.ToUtc > last);
    }

    [Fact]
    public async Task Open_param_loads_only_that_list()
    {
        using var f = new SiteFactory();
        await Seed(f, 120, DateTime.UtcNow);
        var admin = await AdminSession.SignedInAsync(f);

        var html = await (await admin.GetAsync("/admin/traffic?open=paths")).Content.ReadAsStringAsync();

        var folds = Regex.Split(html, "<details id=\"traffic-(?:list-[a-z]+|routes)\" class=\"k-fold\"");
        Assert.Equal(10, folds.Length); // the text before the first fold, Slowest routes, then the eight ranked lists
        // Split consumes the opening tag, so each block starts with the attributes after the class.
        var paths = folds[2];
        var countries = folds[3];
        Assert.StartsWith(" open=", paths);
        Assert.Contains("class=\"k-adm-rank-row\"", paths);
        Assert.False(countries.StartsWith(" open", StringComparison.Ordinal));
        Assert.DoesNotContain("class=\"k-adm-rank-row\"", countries);
        Assert.Contains("open=paths%2Ccountries", countries);
    }

    [Fact]
    public async Task Older_and_newer_links_keep_filters()
    {
        using var f = new SiteFactory();
        await SaveSettings(f, s => s with { AdminListPageSize = 25 });
        var admin = await AdminSession.SignedInAsync(f);
        await Seed(f, 120, DateTime.UtcNow);

        // The path filter keeps this test's own requests (each GET is logged too) out of the counts.
        var first = await (await admin.GetAsync("/admin/traffic?path=%2Fpage%2F&status=200")).Content.ReadAsStringAsync();
        Assert.Equal(25, RowMarker.Matches(first).Count);
        Assert.DoesNotContain("data-pager-newer", first);
        var older = Regex.Match(first, "href=\"([^\"]+)\"[^>]*rel=\"next\"").Groups[1].Value;
        Assert.Contains("status=200", older);
        Assert.Contains("before=", older);

        var second = await (await admin.GetAsync(System.Net.WebUtility.HtmlDecode(older))).Content.ReadAsStringAsync();
        Assert.Equal(25, RowMarker.Matches(second).Count);
        var newer = Regex.Match(second, "href=\"([^\"]+)\"[^>]*rel=\"prev\"").Groups[1].Value;
        Assert.Contains("status=200", newer);
        Assert.Contains("after=", newer);
        Assert.DoesNotContain("before=", newer);

        // The cursor past the oldest row: no rows, the count is still shown, and Newer leads back.
        var edge = await (await admin.GetAsync("/admin/traffic?path=%2Fpage%2F&before=1-1")).Content.ReadAsStringAsync();
        Assert.Equal(0, RowMarker.Matches(edge).Count);
        Assert.Contains("data-traffic-total=\"120\"", edge);
        Assert.Contains("data-pager-newer", edge);
        Assert.DoesNotContain("data-pager-older", edge);

        // Garbage is the first page, and an old page-number link still loads.
        var garbage = await (await admin.GetAsync("/admin/traffic?path=%2Fpage%2F&status=200&before=zzz&page=2")).Content.ReadAsStringAsync();
        Assert.Equal(25, RowMarker.Matches(garbage).Count);
        Assert.DoesNotContain("data-pager-newer", garbage);
    }

    [Fact]
    public async Task Wide_custom_range_is_clamped()
    {
        using var f = new SiteFactory();
        await SaveSettings(f, s => s with { TrafficMaxWindowDays = 30 });
        var admin = await AdminSession.SignedInAsync(f);

        var html = await (await admin.GetAsync("/admin/traffic?range=custom&from=2020-01-01&to=2026-11-23")).Content.ReadAsStringAsync();

        Assert.Contains("The range was cut to the last 30 days.", html);
        Assert.DoesNotContain("value=\"2020-01-01\"", html);
    }

    [Fact]
    public void Ninety_days_with_a_thirty_day_limit_is_clamped()
    {
        var now = new DateTime(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);

        var q = AdminTrafficController.ToQuery(new TrafficFilterForm { Range = "90d" }, now, 30, 25, out var clamped);

        Assert.True(clamped);
        Assert.Equal(TimeSpan.FromDays(30), q.ToUtc - q.FromUtc);
        Assert.Equal(25, q.Size);
    }

    [Theory]
    [InlineData("90d", null)]
    [InlineData("custom", "2020-01-01")]
    public void Follow_up_links_preserve_the_clamped_window(string range, string? from)
    {
        var now = new DateTime(2026, 11, 23, 17, 20, 0, DateTimeKind.Utc);
        var form = new TrafficFilterForm { Range = range, From = from };
        var initial = AdminTrafficController.ToQuery(form, now, 30, 25, out var clamped);
        var url = AdminTrafficController.Url(form, ("open", "paths"));
        var values = QueryHelpers.ParseQuery(new Uri("https://example.test" + url).Query);
        var followUp = new TrafficFilterForm
        {
            Range = values["range"].ToString(),
            From = values["from"].ToString(),
            To = values["to"].ToString(),
        };

        var linked = AdminTrafficController.ToQuery(followUp, now.AddDays(1), 30, 25, out _);

        Assert.True(clamped);
        Assert.Equal(initial.FromUtc, linked.FromUtc);
        Assert.Equal(initial.ToUtc, linked.ToUtc);
        Assert.InRange(now, initial.FromUtc, initial.ToUtc.AddTicks(-1));
    }

    [Fact]
    public void A_day_within_a_thirty_day_limit_is_not_clamped()
    {
        var now = new DateTime(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);

        AdminTrafficController.ToQuery(new TrafficFilterForm { Range = "24h" }, now, 30, 25, out var clamped);

        Assert.False(clamped);
    }

    [Fact]
    public void Wide_custom_dates_are_clamped_and_the_form_shows_the_clamped_start()
    {
        var now = new DateTime(2026, 11, 23, 12, 0, 0, DateTimeKind.Utc);
        var form = new TrafficFilterForm
        {
            Range = "custom",
            From = "2020-01-01",
            To = "2026-11-23",
        };

        var q = AdminTrafficController.ToQuery(form, now, 30, 25, out var clamped);

        Assert.True(clamped);
        Assert.Equal(TimeSpan.FromDays(30), q.ToUtc - q.FromUtc);
        Assert.Equal("2026-10-25", form.From);
    }

    [Fact]
    public async Task Too_slow_shows_a_notice_not_a_500()
    {
        using var f = new SiteFactory();
        await SaveSettings(f, s => s with { SummaryTimeoutSeconds = 1, SummaryCacheSeconds = 0 });
        // TrafficStats is sealed, so the slow read is injected through its test seam on the shared singleton.
        f.Services.GetRequiredService<TrafficStats>().SqlTransform = s =>
            s.Contains("AS Requests", StringComparison.Ordinal)
                ? "SELECT SLEEP(3) AS Requests, 0 AS UniqueIps, 0 AS Users, 0 AS ClientErrors, 0 AS ServerErrors, 0 AS AvgMs"
                : s;
        var admin = await AdminSession.SignedInAsync(f);

        var res = await admin.GetAsync("/admin/traffic");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("That summary took too long and was stopped to protect the server.", html);
        Assert.Contains("id=\"f-range\"", html);
        Assert.Contains("data-traffic-settings", html);
    }

    [Fact]
    public void OpenKinds_parses()
    {
        var set = AdminTrafficController.OpenKinds("paths, IPS,nope");

        Assert.True(set.SetEquals(new[] { TrafficTopKind.Paths, TrafficTopKind.Ips }), "expected exactly Paths and Ips");
    }

    [Fact]
    public async Task Arabic_page_shows_the_pager_in_arabic_and_rtl()
    {
        using var f = new SiteFactory();
        await SaveSettings(f, s => s with { AdminListPageSize = 25 });
        var admin = await AdminSession.SignedInAsync(f);
        await Seed(f, 120, DateTime.UtcNow);
        admin.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");

        var html = await (await admin.GetAsync("/admin/traffic?path=%2Fpage%2F")).Content.ReadAsStringAsync();

        Assert.Contains("aria-label=\"سجلات أقدم\"", html);
        Assert.Contains("dir=\"rtl\"", html);
    }

    /// <summary>Inserts one request-log row per duration for <paramref name="route"/>, logged now.</summary>
    private static async Task InsertRouteRows(SiteFactory f, string route, IEnumerable<int> durationsMs)
    {
        var db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var ms in durationsMs)
            await db.ExecuteAsync(
                "INSERT INTO request_log (utc, method, path, status, duration_ms, device, route) "
                    + "VALUES (@utc, 'GET', '/players/1', 200, @ms, 'desktop', @route)",
                new
                {
                    utc = DateTime.UtcNow,
                    ms,
                    route,
                }
            );
    }

    [Fact]
    public async Task Slowest_routes_fold_shows_route_samples_and_p95_in_english_and_arabic()
    {
        using var f = new SiteFactory();
        await SaveSettings(f, s => s with { RouteLatencyMinSamples = 20 });
        await InsertRouteRows(f, "players/{id}", Enumerable.Range(1, 40));
        var admin = await AdminSession.SignedInAsync(f);

        var html = await (await admin.GetAsync("/admin/traffic")).Content.ReadAsStringAsync();

        Assert.Contains("Slowest routes", html);
        // 40 samples: p50 is the 20th, p95 the 38th (nearest rank).
        var row = Regex.Match(html, @"<tr[^>]*data-route-row[^>]*>(.*?)</tr>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("players/{id}", row);
        Assert.Contains(">40<", row);
        Assert.Contains(">38<", row);
        Assert.DoesNotContain("<h1", html.Substring(html.IndexOf("Slowest routes", StringComparison.Ordinal)));

        admin.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");
        var arabic = await (await admin.GetAsync("/admin/traffic")).Content.ReadAsStringAsync();

        Assert.Contains("أبطأ المسارات", arabic);
        Assert.Contains("players/{id}", arabic);
    }

    [Fact]
    public async Task Slowest_routes_shows_an_empty_state_when_no_route_has_enough_samples()
    {
        using var f = new SiteFactory();
        await SaveSettings(f, s => s with { RouteLatencyMinSamples = 20 });
        await InsertRouteRows(f, "players/{id}", Enumerable.Range(1, 19));
        var admin = await AdminSession.SignedInAsync(f);

        var html = await (await admin.GetAsync("/admin/traffic")).Content.ReadAsStringAsync();

        Assert.Contains("data-traffic-routes-empty", html);
        Assert.DoesNotContain("data-route-row", html);
    }

    [Fact]
    public async Task Route_latency_settings_save_reload_and_reject_out_of_range_values()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();

        var bad = await admin.PostFormAsync(
            "/admin/traffic",
            "/admin/traffic/settings",
            new()
            {
                ["enabled"] = "true",
                ["retentionDays"] = "30",
                ["routeLatencyRows"] = "4",
                ["routeLatencyMinSamples"] = "5",
            }
        );
        Assert.Contains("error=routeRange", bad.Headers.Location!.OriginalString);
        Assert.Equal(25, (await settings.GetAsync()).RouteLatencyRows);

        var notice = await (await admin.GetAsync("/admin/traffic?error=routeRange")).Content.ReadAsStringAsync();
        Assert.Contains("data-admin-error=\"routeRange\"", notice);

        var ok = await admin.PostFormAsync(
            "/admin/traffic",
            "/admin/traffic/settings",
            new()
            {
                ["enabled"] = "true",
                ["retentionDays"] = "30",
                ["routeLatencyRows"] = "10",
                ["routeLatencyMinSamples"] = "5",
            }
        );
        Assert.Contains("done=saved", ok.Headers.Location!.OriginalString);
        var saved = await settings.GetAsync();
        Assert.Equal(10, saved.RouteLatencyRows);
        Assert.Equal(5, saved.RouteLatencyMinSamples);

        var html = await (await admin.GetAsync("/admin/traffic")).Content.ReadAsStringAsync();
        Assert.Contains("name=\"routeLatencyRows\" type=\"number\" min=\"5\" max=\"200\" required value=\"10\"", html);
        Assert.Contains("name=\"routeLatencyMinSamples\" type=\"number\" min=\"1\" max=\"100000\" required value=\"5\"", html);
    }

    [Fact]
    public async Task A_slow_route_report_leaves_the_totals_and_says_so_in_its_fold()
    {
        using var f = new SiteFactory();
        await SaveSettings(f, s => s with { SummaryTimeoutSeconds = 1, SummaryCacheSeconds = 0 });
        await InsertRouteRows(f, "players/{id}", Enumerable.Range(1, 40));
        // Only the route report is made too slow; the totals, rows and ranked lists run as usual.
        f.Services.GetRequiredService<TrafficStats>().SqlTransform = s =>
            s.Contains("AS P95Ms", StringComparison.Ordinal)
                ? "SELECT SLEEP(3) AS Route, 0 AS Samples, 0 AS P50Ms, 0 AS P95Ms, 0 AS MaxMs"
                : s;
        var admin = await AdminSession.SignedInAsync(f);

        var html = await (await admin.GetAsync("/admin/traffic")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("data-traffic-too-slow", html); // the page-level notice is for the summary only
        Assert.Matches("data-stat=\"requests\"[^>]*>\\s*<div class=\"k-stat\">\\s*<p class=\"k-stat__label\">[^<]*</p>\\s*<p class=\"k-stat__value k-num\"><span dir=\"ltr\">[0-9]", html);
        Assert.Contains("data-traffic-routes-too-slow", html);
        Assert.Contains("This took too long for the chosen window", html);
        Assert.DoesNotContain("data-traffic-routes-empty", html); // not "no route has enough requests"
    }
}
