using System.Globalization;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Tests.Home;

/// <summary>Alerts from my targets and "since your last visit" (S9-d): the rows, the divider, the new count, the words, the settings.</summary>
public class HomeAlertsUnitTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Says its key and arguments, so the test reads which resource the section asked for.</summary>
    private sealed class KeyLocalizer : IStringLocalizer
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, name + ":" + string.Join("|", arguments));

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    private static TargetAlert Alert(long id, DateTimeOffset created, int target = 1) =>
        new(
            id,
            target,
            created,
            null,
            TargetKind.Kingdom,
            "1241",
            "Kingdom 1241",
            TargetAlertKinds.PowerSwing,
            null,
            -6.5m,
            -90_000_000,
            1241,
            1
        );

    /// <summary>Newest first, one hour apart, the newest at 11:00.</summary>
    private static List<TargetAlert> Hourly(int count) =>
        Enumerable.Range(0, count).Select(i => Alert(100 - i, Now.AddHours(-1 - i), target: i + 1)).ToList();

    private static HomeAlertsVm Build(IReadOnlyList<TargetAlert> alerts, DateTimeOffset? previous, int maxRows = 6, bool tracking = true) =>
        TargetAlertsSection.Build(new KeyLocalizer(), alerts, 10, previous, Now, maxRows, 7, tracking);

    [Fact]
    public void With_three_alerts_after_the_previous_visit_and_one_before_the_header_counts_three_and_the_divider_sits_under_the_third()
    {
        // Alerts at 11:00, 10:00, 09:00 (new) and 08:00 (before the previous visit at 08:30).
        var vm = Build(Hourly(4), Now.AddHours(-3.5));
        Assert.Equal(3, vm.NewCount);
        Assert.Equal(3, vm.DividerAfter);
        Assert.Equal(4, vm.Rows.Count);
        Assert.NotNull(vm.SinceText);
    }

    [Fact]
    public void When_every_row_is_new_the_divider_is_the_last_row()
    {
        var vm = Build(Hourly(3), Now.AddDays(-2));
        Assert.Equal(3, vm.NewCount);
        Assert.Equal(vm.Rows.Count, vm.DividerAfter);
    }

    [Fact]
    public void When_nothing_is_new_there_is_no_divider_and_no_count()
    {
        var vm = Build(Hourly(3), Now.AddMinutes(-1));
        Assert.Equal(0, vm.NewCount);
        Assert.Equal(0, vm.DividerAfter);
        Assert.Null(vm.SinceText);
    }

    [Fact]
    public void A_first_visit_has_nothing_new()
    {
        var vm = Build(Hourly(3), null);
        Assert.Equal(0, vm.NewCount);
        Assert.Equal(0, vm.DividerAfter);
        Assert.Null(vm.SinceText);
    }

    [Fact]
    public void More_alerts_than_the_row_limit_show_the_limit_and_count_the_rest_as_new_and_in_total()
    {
        var vm = Build(Hourly(9), Now.AddDays(-1), maxRows: 4);
        Assert.Equal(4, vm.Rows.Count);
        Assert.Equal(4, vm.DividerAfter);
        Assert.Equal(9, vm.NewCount);
        Assert.Equal(9, vm.Total);
        Assert.True(vm.HasMore);
    }

    [Fact]
    public void A_roster_summary_right_after_the_last_row_shown_comes_with_it()
    {
        // Five roster alerts on one alliance and day, two kept a day: lines 5, 4 and "3 more". Two rows keep the summary with them, as My targets does.
        var day = DateOnly.FromDateTime(Now.UtcDateTime);
        var alerts = Enumerable
            .Range(0, 5)
            .Select(i => new TargetAlert(
                5 - i,
                2,
                Now.AddHours(-1 - i),
                null,
                TargetKind.Alliance,
                "1241/NAM",
                "NAM",
                TargetAlertKinds.Roster,
                new ChangeEventVm(5 - i, ChangeKinds.Alliance, 9, 55, ChangeKinds.MemberJoined, day, null, null, null, null, 1, null),
                null,
                null,
                null,
                1
            ))
            .ToList();
        var vm = TargetAlertsSection.Build(new KeyLocalizer(), alerts, 2, Now.AddDays(-1), Now, 2, 7, tracking: true);
        Assert.Equal(3, vm.Rows.Count);
        Assert.Equal(3, vm.Total);
        Assert.False(vm.HasMore);
    }

    [Fact]
    public void A_capped_read_says_at_least_for_the_total_and_for_a_new_count_that_reaches_it()
    {
        var vm = TargetAlertsSection.Build(new KeyLocalizer(), Hourly(9), 10, Now.AddDays(-1), Now, 4, 7, tracking: true, capped: true);
        Assert.Equal("\u20669+\u2069", vm.CountText(vm.Total));
        Assert.Equal("\u20669+\u2069", vm.CountText(vm.NewCount));
        Assert.Equal("\u20664\u2069", vm.CountText(4));
        Assert.Equal("\u20669\u2069", Build(Hourly(9), Now.AddDays(-1), maxRows: 4).CountText(9));
    }

    [Fact]
    public void No_alerts_keep_whether_the_member_tracks_anyone()
    {
        Assert.False(Build([], Now.AddDays(-1), tracking: false).Tracking);
        var quiet = Build([], Now.AddDays(-1), tracking: true);
        Assert.True(quiet.Tracking);
        Assert.Empty(quiet.Rows);
        Assert.Equal(7, quiet.WindowDays);
    }

    [Fact]
    public void The_window_starts_that_many_days_back() => Assert.Equal(Now.AddDays(-7), TargetAlertsSection.Since(Now, 7));

    [Theory]
    [InlineData(0, "Home.Alerts.When:Home.Alerts.Today|09:30")]
    [InlineData(1, "Home.Alerts.When:Home.Alerts.Yesterday|09:30")]
    [InlineData(3, "Home.Alerts.When:Mon|09:30")]
    [InlineData(10, "30 Nov")]
    public void The_divider_time_reads_today_yesterday_a_weekday_or_a_date(int daysAgo, string expected)
    {
        var previous = new DateTimeOffset(2026, 12, 10, 9, 30, 0, TimeSpan.Zero).AddDays(-daysAgo);
        using var culture = new CultureScope("en");
        Assert.Equal(expected, TargetAlertsSection.When(new KeyLocalizer(), previous, Now));
    }

    [Fact]
    public void The_visit_upsert_never_moves_the_marker_back()
    {
        Assert.Contains("last_utc     = GREATEST(last_utc, @now)", HomeVisits.UpsertSql);
    }

    [Fact]
    public void The_three_settings_are_in_the_catalog_with_the_spec_defaults_and_limits()
    {
        var defs = HomeSettings.Definitions.ToDictionary(d => d.Key);
        Assert.Equal(6, (int)defs[HomeSettings.AlertsMaxRows.Key].Default);
        Assert.Equal(7, (int)defs[HomeSettings.AlertsWindowDays.Key].Default);
        Assert.Equal(100, (int)defs[HomeSettings.AlertsFetchCap.Key].Default);
        Assert.Equal(20d, defs[HomeSettings.AlertsFetchCap.Key].Min);
        Assert.Equal(30, (int)defs[HomeSettings.VisitGapMinutes.Key].Default);
        Assert.Equal(5d, defs[HomeSettings.VisitGapMinutes.Key].Min);
        Assert.Equal(1440d, defs[HomeSettings.VisitGapMinutes.Key].Max);
    }

    private sealed class CultureScope : IDisposable
    {
        private readonly CultureInfo _previous = CultureInfo.CurrentCulture;

        public CultureScope(string name) => CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);

        public void Dispose() => CultureInfo.CurrentCulture = _previous;
    }
}

/// <summary>The visit marker's SQL on the test schema (CI runs it): the left-to-right assignment and the gap.</summary>
public class HomeVisitsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_reload_inside_the_gap_keeps_the_previous_visit_and_a_later_view_moves_it()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var visits = f.Services.GetRequiredService<IHomeVisits>();
        await db.ExecuteAsync(
            "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (9101, 'Visitor', REPEAT('a', 32), UTC_TIMESTAMP(6))"
        );

        Assert.Null(await visits.TouchAsync(9101, T0)); // first visit
        Assert.Null(await visits.TouchAsync(9101, T0.AddMinutes(10))); // a reload inside the 30 minute gap: still the first visit
        Assert.Equal(T0.AddMinutes(10), await visits.TouchAsync(9101, T0.AddMinutes(41))); // 31 minutes after the last view: the last view is now "previous"
        Assert.Equal(T0.AddMinutes(10), await visits.TouchAsync(9101, T0.AddMinutes(45))); // and a reload keeps it
    }

    [Fact]
    public async Task The_row_goes_with_the_account()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await db.ExecuteAsync(
            "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (9102, 'Gone', REPEAT('a', 32), UTC_TIMESTAMP(6))"
        );
        await f.Services.GetRequiredService<IHomeVisits>().TouchAsync(9102, T0);
        await db.ExecuteAsync("DELETE FROM users WHERE id = 9102");
        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM user_home_visit WHERE user_id = 9102"));
    }
}
