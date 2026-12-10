using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Features.Shell;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Shell;

/// <summary>The header strip (S7-b): what the builder shows, what it asks the schedule for, its cache, and the path and settings rules.</summary>
public class DayStripBuilderTests
{
    private static readonly DateTime Noon = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>Settings from a map; any key not in the map reads its catalog default, so each test names only what it changes.</summary>
    private sealed class FakeSettings(Dictionary<string, object>? values = null) : ISettings
    {
        public T Current<T>(SettingKey<T> key) =>
            (T)(values is not null && values.TryGetValue(key.Key, out var v) ? v : SettingsCatalog.Find(key.Key).Default);

        public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

        public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) =>
            throw new NotSupportedException();

        public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) =>
            throw new NotSupportedException();
    }

    private sealed class FakeSite : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(new SiteSettings());

        public Task SaveAsync(SiteSettings s, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeSchedule(IReadOnlyList<ScheduleItem> items, Exception? fails = null, bool partial = false) : IScheduleService
    {
        public List<ScheduleQuery> Queries { get; } = [];

        public Task<ScheduleResult> GetAsync(ScheduleQuery q, CancellationToken ct)
        {
            Queries.Add(q);
            if (fails is not null)
                throw fails;
            return Task.FromResult(new ScheduleResult(items, partial, new Dictionary<ScheduleKind, DateTimeOffset?>()));
        }

        public Task<ScheduleItem?> FindAsync(string itemKey, CancellationToken ct) => throw new NotSupportedException();

        public Task<ScheduleItem?> NextAsync(ScheduleKind? kind, int? kid, CancellationToken ct) => throw new NotSupportedException();

        public Task<ScheduleItem?> LiveNowAsync(int? kid, CancellationToken ct) => throw new NotSupportedException();
    }

    private sealed class KeyLocalizer : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    private static ScheduleItem Item(string title, DateTime start, ScheduleState state = ScheduleState.Upcoming) =>
        new(
            $"api:1241:{title}:{start:HHmm}",
            ScheduleKind.ApiEvent,
            [],
            title,
            null,
            null,
            start,
            start.AddHours(1),
            state,
            ScheduleConfidence.Confirmed,
            1241,
            null,
            null,
            null,
            false,
            null,
            null
        );

    private static DayStripBuilder Builder(FakeSchedule schedule, FakeSettings? settings = null, IMemoryCache? cache = null) =>
        new(
            schedule,
            settings ?? new FakeSettings(),
            new FakeSite(),
            cache ?? new MemoryCache(new MemoryCacheOptions()),
            new FakeTimeProvider(new DateTimeOffset(Noon)),
            new KeyLocalizer(),
            NullLogger<DayStripBuilder>.Instance
        );

    private static readonly DayStripRequest Visitor = new(1241, "en", TimeZoneInfo.Utc);

    [Fact]
    public async Task Shows_the_first_max_items_chips_and_counts_the_rest_as_more()
    {
        var items = new[]
        {
            Item("Bear", Noon.AddHours(1)),
            Item("Clash", Noon.AddHours(2), ScheduleState.Live),
            Item("Hunt", Noon.AddHours(3)),
            Item("Late", Noon.AddHours(4)),
            Item("Later", Noon.AddHours(5)),
        };
        var schedule = new FakeSchedule(items);

        var vm = await Builder(schedule).BuildAsync(Visitor, default);

        Assert.NotNull(vm);
        Assert.Equal(["Bear", "Clash", "Hunt"], vm!.Chips.Select(c => c.Title));
        Assert.Equal(2, vm.Extra);
        Assert.False(vm.Chips[0].Live);
        Assert.True(vm.Chips[1].Live);
        Assert.Equal("13:00", vm.Chips[0].Clock);
        Assert.StartsWith("/schedule?", vm.ScheduleUrl);
        Assert.Contains("view=today", vm.ScheduleUrl);
        Assert.Contains("kingdom=1241", vm.ScheduleUrl);
    }

    [Fact]
    public async Task Asks_the_schedule_for_now_to_the_next_reset_for_the_kingdom_with_the_probe_limit()
    {
        var schedule = new FakeSchedule([]);

        await Builder(schedule).BuildAsync(Visitor, default);

        var q = Assert.Single(schedule.Queries);
        Assert.Equal(Noon, q.FromUtc);
        Assert.Equal(new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc), q.ToUtc);
        Assert.Equal(1241, q.Kid);
        Assert.Null(q.Aid);
        Assert.Null(q.GovernorId);
        Assert.Equal(3 + DayStripSettings.MoreProbe, q.Limit);
        Assert.Equal(
            new HashSet<ScheduleKind> { ScheduleKind.KvkDay, ScheduleKind.ApiEvent, ScheduleKind.OwnerEvent, ScheduleKind.BearHunt },
            q.Kinds
        );
    }

    [Fact]
    public async Task Ended_and_cancelled_items_are_not_shown()
    {
        var schedule = new FakeSchedule([
            Item("Done", Noon.AddHours(-2), ScheduleState.Ended),
            Item("Off", Noon.AddHours(1), ScheduleState.Cancelled),
        ]);

        var vm = await Builder(schedule).BuildAsync(Visitor, default);

        Assert.NotNull(vm);
        Assert.Empty(vm!.Chips);
    }

    [Fact]
    public async Task Without_a_kingdom_only_the_reset_block_shows_and_the_schedule_is_not_asked()
    {
        var schedule = new FakeSchedule([Item("Bear", Noon.AddHours(1))]);

        var vm = await Builder(schedule).BuildAsync(new DayStripRequest(null, "en", TimeZoneInfo.Utc), default);

        Assert.NotNull(vm);
        Assert.NotNull(vm!.Countdown);
        Assert.Empty(vm.Chips);
        Assert.False(vm.ShowToday);
        Assert.Empty(schedule.Queries);
    }

    [Fact]
    public async Task With_the_reset_block_off_and_nothing_today_there_is_no_strip()
    {
        var settings = new FakeSettings(new Dictionary<string, object> { ["strip.show_reset"] = false });

        var vm = await Builder(new FakeSchedule([]), settings).BuildAsync(Visitor, default);

        Assert.Null(vm);
    }

    [Fact]
    public async Task The_reset_countdown_repeats_daily_and_never_reloads_the_page()
    {
        var vm = await Builder(new FakeSchedule([])).BuildAsync(Visitor, default);

        Assert.NotNull(vm!.Countdown);
        Assert.Equal(GameCalendarService.ResetPeriodSeconds, vm!.Countdown!.RepeatSeconds);
        Assert.False(vm.Countdown.ReloadAtZero);
        Assert.False(vm.Countdown.ShowDays);
        // On every page: the minute line is not a live region, so it is never announced by itself.
        Assert.False(vm.Countdown.Announce);
        Assert.Equal(new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc), vm.Countdown.TargetUtc);
    }

    [Fact]
    public async Task A_failed_schedule_read_leaves_the_reset_block_and_no_exception()
    {
        var schedule = new FakeSchedule([], new InvalidOperationException("source down"));

        var vm = await Builder(schedule).BuildAsync(Visitor, default);

        Assert.NotNull(vm);
        Assert.NotNull(vm!.Countdown);
        Assert.Empty(vm.Chips);
        Assert.False(vm.ShowToday);
    }

    [Fact]
    public async Task Nothing_today_says_so_but_a_failed_source_with_nothing_back_shows_the_reset_block_alone()
    {
        var empty = await Builder(new FakeSchedule([])).BuildAsync(Visitor, default);
        Assert.True(empty!.ShowToday);
        Assert.Empty(empty.Chips);

        var partialEmpty = await Builder(new FakeSchedule([], partial: true)).BuildAsync(Visitor, default);
        Assert.False(partialEmpty!.ShowToday);

        // A source failed but others answered: what came back is shown.
        var partialSome = await Builder(new FakeSchedule([Item("Bear", Noon.AddHours(1))], partial: true)).BuildAsync(Visitor, default);
        Assert.True(partialSome!.ShowToday);
        Assert.Single(partialSome.Chips);
    }

    [Fact]
    public async Task A_second_request_in_the_cache_window_reads_the_schedule_once()
    {
        var schedule = new FakeSchedule([Item("Bear", Noon.AddHours(1))]);
        var builder = Builder(schedule);

        await builder.BuildAsync(Visitor, default);
        var again = await builder.BuildAsync(Visitor, default);

        Assert.Single(schedule.Queries);
        Assert.Single(again!.Chips);
    }

    [Fact]
    public async Task Unknown_kind_tokens_are_ignored_and_no_known_kind_means_no_items()
    {
        var settings = new FakeSettings(new Dictionary<string, object> { ["strip.include_kinds"] = new[] { "nope", "bogus" } });
        var schedule = new FakeSchedule([Item("Bear", Noon.AddHours(1))]);

        var vm = await Builder(schedule, settings).BuildAsync(Visitor, default);

        Assert.Empty(schedule.Queries);
        Assert.Empty(vm!.Chips);
        Assert.False(vm.ShowToday);
    }

    [Fact]
    public async Task Dismissal_zero_means_the_strip_cannot_be_dismissed()
    {
        var settings = new FakeSettings(new Dictionary<string, object> { ["strip.dismiss_hours"] = 0 });

        var vm = await Builder(new FakeSchedule([]), settings).BuildAsync(Visitor, default);

        Assert.False(vm!.Dismissible);
        Assert.True((await Builder(new FakeSchedule([])).BuildAsync(Visitor, default))!.Dismissible);
    }

    [Theory]
    [InlineData("/schedule", true)]
    [InlineData("/schedule/", true)]
    [InlineData("/Schedule/today", true)]
    [InlineData("/schedule-x", false)]
    [InlineData("/home", false)]
    [InlineData("/", false)]
    public void Hide_paths_match_on_a_segment_boundary_ignoring_case(string path, bool hidden)
    {
        Assert.Equal(hidden, DayStripBuilder.IsHiddenPath(path, ["/schedule", "/admin", "/signin"]));
    }

    [Fact]
    public void Blank_hide_entries_hide_nothing()
    {
        Assert.False(DayStripBuilder.IsHiddenPath("/home", ["", " "]));
    }

    [Fact]
    public void The_kinds_setting_rejects_unknown_and_repeated_tokens()
    {
        var validate = SettingsCatalog.Find("strip.include_kinds").Validate!;
        Assert.NotNull(validate(new List<string> { "kvk", "bogus" }));
        Assert.NotNull(validate(new List<string> { "kvk", "kvk" }));
        Assert.Null(validate(new List<string> { "kvk", "api", "owner", "hunt", "reset" }));
    }

    [Fact]
    public void The_hide_paths_setting_requires_a_leading_slash()
    {
        var validate = SettingsCatalog.Find("strip.hide_paths").Validate!;
        Assert.NotNull(validate(new List<string> { "schedule" }));
        Assert.Null(validate(new List<string> { "/schedule", "/admin" }));
    }
}
