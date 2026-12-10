using System.Globalization;
using System.Security.Claims;
using Dapper;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.FeatureUse;
using Kingshot_Utils.Features.Search;
using Kingshot_Utils.Tests.Insights;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.FeatureUse;

/// <summary>K4a: the counters keep only a catalog feature, a week, a language and a role.</summary>
public class FeatureUseTests
{
    private static readonly DateTimeOffset Wednesday = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Every_catalog_row_address_classifies_to_a_catalog_key()
    {
        foreach (var row in PageCatalog.Rows)
        {
            var href = row.Href.Replace("{kid}", "123");
            var key = FeatureUseClassifier.Feature(href);
            Assert.NotNull(key);
            Assert.Contains(PageCatalog.Rows, r => r.Key == key);
        }
    }

    [Fact]
    public void An_unknown_path_has_no_feature_and_ids_never_become_a_key()
    {
        Assert.Null(FeatureUseClassifier.Feature("/nothing/here"));
        Assert.Null(FeatureUseClassifier.Feature("/players/9876543/secret"));
        Assert.Null(FeatureUseClassifier.Feature("/robots.txt"));
        var key = FeatureUseClassifier.Feature("/kingdoms/777/boards/personal_power");
        Assert.Equal("boards", key);
        Assert.Equal("boards", FeatureUseClassifier.Feature("/kingdoms/777/boards/kills")); // every board, not only the catalog's example
        Assert.Equal("boards", FeatureUseClassifier.Feature("/kingdoms/777/boards"));
    }

    [Fact]
    public void A_path_that_continues_a_row_address_belongs_to_that_row_and_home_matches_only_itself()
    {
        Assert.Equal("admin-changelog", FeatureUseClassifier.Feature("/admin/changelog/5"));
        Assert.Equal("admin-changelog", FeatureUseClassifier.Feature("/ADMIN/Changelog"));
        Assert.NotNull(FeatureUseClassifier.Feature("/"));
        Assert.Null(FeatureUseClassifier.Feature("/zzz"));
    }

    [Fact]
    public void Role_is_guest_user_manager_or_owner()
    {
        Assert.Equal("guest", FeatureUseClassifier.Role(new ClaimsPrincipal(new ClaimsIdentity())));
        Assert.Equal("user", FeatureUseClassifier.Role(Principal("cookie")));
        Assert.Equal("manager", FeatureUseClassifier.Role(Principal("cookie", Roles.Manager)));
        Assert.Equal("owner", FeatureUseClassifier.Role(Principal("cookie", Roles.Owner)));
        Assert.Equal("owner", FeatureUseClassifier.Role(Principal(AdminAuth.Scheme)));
    }

    private static ClaimsPrincipal Principal(string scheme, params string[] roles) =>
        new(new ClaimsIdentity(roles.Select(r => new Claim(ClaimTypes.Role, r)), scheme));

    [Fact]
    public void The_week_starts_on_monday_utc()
    {
        Assert.Equal(new DateOnly(2026, 12, 7), FeatureUseClassifier.WeekStart(Wednesday.UtcDateTime));
        Assert.Equal(new DateOnly(2026, 12, 7), FeatureUseClassifier.WeekStart(new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateOnly(2026, 12, 7), FeatureUseClassifier.WeekStart(new DateTime(2026, 12, 13, 23, 59, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateOnly(2026, 12, 14), FeatureUseClassifier.WeekStart(new DateTime(2026, 12, 14, 0, 0, 1, DateTimeKind.Utc)));
    }

    [Fact]
    public void The_report_pivots_filters_and_leaves_the_breakdowns_unfiltered()
    {
        var thisWeek = new DateTime(2026, 12, 7);
        var lastWeek = new DateTime(2026, 11, 30);
        var rows = new[]
        {
            new FeatureUseRow
            {
                WeekStart = thisWeek,
                Feature = "events",
                Lang = "en",
                Role = "user",
                Hits = 5,
            },
            new FeatureUseRow
            {
                WeekStart = thisWeek,
                Feature = "events",
                Lang = "ar",
                Role = "guest",
                Hits = 2,
            },
            new FeatureUseRow
            {
                WeekStart = lastWeek,
                Feature = "events",
                Lang = "en",
                Role = "user",
                Hits = 1,
            },
            new FeatureUseRow
            {
                WeekStart = lastWeek,
                Feature = "kvk",
                Lang = "ar",
                Role = "user",
                Hits = 4,
            },
            new FeatureUseRow
            {
                WeekStart = new DateTime(2026, 1, 5),
                Feature = "kvk",
                Lang = "ar",
                Role = "user",
                Hits = 99,
            },
        };

        var all = FeatureUseReport.Build(rows, Wednesday.UtcDateTime, 2, null, null);
        Assert.Equal([new DateOnly(2026, 11, 30), new DateOnly(2026, 12, 7)], all.Weeks);
        Assert.Equal(12, all.Total);
        Assert.Equal(["events", "kvk"], all.Lines.Select(l => l.Feature));
        Assert.Equal([1L, 7L], all.Lines[0].PerWeek);
        Assert.Equal([4L, 0L], all.Lines[1].PerWeek);
        Assert.Equal([5L, 7L], all.WeekTotals);

        var arabic = FeatureUseReport.Build(rows, Wednesday.UtcDateTime, 2, "ar", null);
        Assert.Equal(6, arabic.Total);
        Assert.Equal(12, arabic.ByLang.Sum(p => p.Value)); // the split ignores the filter
        Assert.Equal(["ar", "en"], arabic.ByLang.Select(p => p.Key)); // 6 and 6: ties by name
    }

    [Fact]
    public void Roles_in_the_split_follow_the_fixed_order()
    {
        var rows = new[]
        {
            new FeatureUseRow
            {
                WeekStart = new DateTime(2026, 12, 7),
                Feature = "events",
                Lang = "en",
                Role = "owner",
                Hits = 1,
            },
            new FeatureUseRow
            {
                WeekStart = new DateTime(2026, 12, 7),
                Feature = "events",
                Lang = "en",
                Role = "guest",
                Hits = 1,
            },
            new FeatureUseRow
            {
                WeekStart = new DateTime(2026, 12, 7),
                Feature = "events",
                Lang = "en",
                Role = "user",
                Hits = 1,
            },
        };
        Assert.Equal(
            ["guest", "user", "owner"],
            FeatureUseReport.Build(rows, Wednesday.UtcDateTime, 1, null, null).ByRole.Select(p => p.Key)
        );
    }

    private static DefaultHttpContext Page(
        string path,
        string? lang = "en",
        int status = 200,
        string method = "GET",
        string contentType = "text/html; charset=utf-8",
        string ua = "Mozilla/5.0 (Windows NT 10.0) Chrome/120 Safari/537.36"
    )
    {
        var context = new DefaultHttpContext();
        context.Request.Method = method;
        context.Request.Path = path;
        context.Request.Headers.UserAgent = ua;
        context.Response.StatusCode = status;
        context.Response.ContentType = contentType;
        if (lang is not null)
            context.Features.Set<IRequestCultureFeature>(
                new RequestCultureFeature(new RequestCulture(CultureInfo.GetCultureInfo(lang)), null)
            );
        return context;
    }

    private sealed record Run(FeatureUseCounter Counter, TestSettings Settings, FeatureUseMiddleware Middleware, RecordingDb Db);

    private static Run Start()
    {
        var db = new RecordingDb();
        var settings = new TestSettings();
        var time = new FakeTimeProvider(Wednesday);
        var counter = new FeatureUseCounter(db, settings, time);
        return new Run(counter, settings, new FeatureUseMiddleware(_ => Task.CompletedTask, counter, settings, time), db);
    }

    [Fact]
    public async Task A_shown_page_is_counted_with_its_week_language_and_role_and_nothing_else()
    {
        var run = Start();
        var context = Page("/schedule", "ar");
        context.User = Principal("cookie");
        await run.Middleware.InvokeAsync(context);
        await run.Counter.FlushAsync();

        var sql = Assert.Single(run.Db.Sql);
        Assert.Contains("INSERT INTO feature_use (week_start, feature, lang, role, hits)", sql);
        Assert.Contains("ON DUPLICATE KEY UPDATE hits = feature_use.hits + new.hits", sql);
        var args = run.Db.Args.Single();
        Assert.Equal(new DateTime(2026, 12, 7), args.Get<DateTime>("w0"));
        Assert.Equal("events", args.Get<string>("f0"));
        Assert.Equal("ar", args.Get<string>("l0"));
        Assert.Equal("user", args.Get<string>("r0"));
        Assert.Equal(1L, args.Get<long>("h0"));
        Assert.Equal(["f0", "h0", "l0", "r0", "w0"], args.ParameterNames.Order());
    }

    [Fact]
    public async Task Counts_of_the_same_cell_are_merged_before_saving()
    {
        var run = Start();
        for (var i = 0; i < 3; i++)
            await run.Middleware.InvokeAsync(Page("/schedule"));
        await run.Counter.FlushAsync();
        Assert.Equal(3L, run.Db.Args.Single().Get<long>("h0"));
        Assert.Equal(0, run.Counter.Pending);
        await run.Counter.FlushAsync();
        Assert.Single(run.Db.Sql); // nothing left to save
    }

    [Theory]
    [InlineData("/schedule", "en", 404, "GET", "text/html")]
    [InlineData("/schedule", "en", 302, "GET", "text/html")]
    [InlineData("/schedule", "en", 200, "POST", "text/html")]
    [InlineData("/schedule", "en", 200, "GET", "application/json")]
    [InlineData("/schedule", null, 200, "GET", "text/html")] // localization did not run
    [InlineData("/css/site.css", "en", 200, "GET", "text/html")]
    [InlineData("/players/12345", "en", 200, "GET", "text/html")] // no catalog row: an id is never a label
    public async Task Requests_that_are_not_a_shown_catalog_page_are_not_counted(
        string path,
        string? lang,
        int status,
        string method,
        string contentType
    )
    {
        var run = Start();
        await run.Middleware.InvokeAsync(Page(path, lang, status, method, contentType));
        Assert.Equal(0, run.Counter.Pending);
    }

    [Theory]
    [InlineData("Sec-Fetch-Mode", "cors", false)] // the search box's suggestions, the recents list
    [InlineData("Sec-Fetch-Mode", "same-origin", false)]
    [InlineData("X-Requested-With", "fetch", false)]
    [InlineData("Sec-Fetch-Mode", "navigate", true)] // a page the visitor opened
    [InlineData("", "", true)] // no header: an older browser or a crawler
    public async Task Script_fetches_of_html_are_not_page_views(string header, string value, bool counted)
    {
        var run = Start();
        var context = Page("/intel/suggest");
        if (header.Length > 0)
            context.Request.Headers[header] = value;
        await run.Middleware.InvokeAsync(context);
        Assert.Equal(counted ? 1 : 0, run.Counter.Pending);
    }

    [Fact]
    public async Task Bots_and_the_owner_are_left_out_unless_the_settings_say_otherwise()
    {
        var run = Start();
        await run.Middleware.InvokeAsync(Page("/schedule", ua: "Googlebot/2.1 (+http://www.google.com/bot.html)"));
        var owner = Page("/schedule");
        owner.User = Principal("cookie", Roles.Owner);
        await run.Middleware.InvokeAsync(owner);
        Assert.Equal(0, run.Counter.Pending);

        run.Settings.Overrides["featureuse.count_bots"] = true;
        run.Settings.Overrides["featureuse.count_owner"] = true;
        await run.Middleware.InvokeAsync(Page("/schedule", ua: "Googlebot/2.1 (+http://www.google.com/bot.html)"));
        await run.Middleware.InvokeAsync(owner);
        Assert.Equal(2, run.Counter.Pending);
    }

    [Fact]
    public async Task Turning_counting_off_stops_it()
    {
        var run = Start();
        run.Settings.Overrides["featureuse.enabled"] = false;
        await run.Middleware.InvokeAsync(Page("/schedule"));
        Assert.Equal(0, run.Counter.Pending);
    }

    [Fact]
    public async Task A_failed_save_keeps_the_counts_for_the_next_try()
    {
        var run = Start();
        await run.Middleware.InvokeAsync(Page("/schedule"));
        run.Db.Fail = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => run.Counter.FlushAsync());
        Assert.Equal(1, run.Counter.Pending);
        run.Db.Fail = false;
        await run.Counter.FlushAsync();
        Assert.Equal(0, run.Counter.Pending);
    }

    private sealed class RecordingDb : IMySqlDb
    {
        public List<string> Sql { get; } = [];
        public List<DynamicParameters> Args { get; } = [];
        public bool Fail { get; set; }

        public Task<int> ExecuteAsync(string sql, object? param = null, CancellationToken ct = default)
        {
            if (Fail)
                throw new InvalidOperationException("the database went away");
            Sql.Add(sql);
            Args.Add((DynamicParameters)param!);
            return Task.FromResult(1);
        }

        public Task<T?> ExecuteScalarAsync<T>(string sql, object? param = null, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<T>> QueryAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => throw new NotSupportedException();

        public Task<T?> QuerySingleOrDefaultAsync<T>(
            string sql,
            object? param = null,
            bool readOnly = false,
            CancellationToken ct = default
        ) => throw new NotSupportedException();

        public Task InTransactionAsync(Func<MySqlConnection, MySqlTransaction, Task> work, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task<MySqlConnection> OpenAsync(bool readOnly = false, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
