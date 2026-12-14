using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.Features.ShareChat;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.ShareChat;

/// <summary>"Copy for chat" for the schedule follows the same kingdom.browse-other rule as the schedule page, and refuses days the schedule cannot show.</summary>
public sealed class ScheduleChatSourceTests
{
    private static readonly ChatContext Context = new("en", [], "Site", "https://example.test");

    private sealed class MemorySettings(SiteSettings s) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(s);

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class Access(bool browseOther) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) =>
            Task.FromResult<FeatureGate>(CanSync(featureKey) ? new FeatureGate.Allowed() : new FeatureGate.Hidden());

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(CanSync(featureKey));

        private bool CanSync(string key) => key != BrowseOtherGate.Feature || browseOther;
    }

    private sealed class CatalogSettings : ISettings
    {
        public T Current<T>(SettingKey<T> key) => (T)SettingsCatalog.Find(key.Key).Default;

        public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

        public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class KeyLocalizer : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, name);

        public LocalizedString this[string name, params object[] arguments] => new(name, name);

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    private sealed class OneItem(ScheduleItem item) : IScheduleService
    {
        public Task<ScheduleResult> GetAsync(ScheduleQuery q, CancellationToken ct) => throw new NotSupportedException();

        public Task<ScheduleItem?> FindAsync(string itemKey, CancellationToken ct) => Task.FromResult<ScheduleItem?>(item);

        public Task<ScheduleItem?> NextAsync(ScheduleKind? kind, int? kid, CancellationToken ct) => throw new NotSupportedException();

        public Task<ScheduleItem?> LiveNowAsync(int? kid, CancellationToken ct) => throw new NotSupportedException();
    }

    private static ScheduleItem KvkItem(int? kid) =>
        new(
            "kvk:1234:1:2", ScheduleKind.KvkDay, [], "KvK day 2", null, null, new DateTime(2026, 12, 14, 12, 0, 0, DateTimeKind.Utc), null,
            ScheduleState.Upcoming, ScheduleConfidence.Confirmed, kid, null, null, null, false, null, null
        );

    private static ScheduleItemChatSource Source(bool browseOther, ScheduleItem item)
    {
        var settings = new MemorySettings(new SiteSettings { HomeKingdomId = 1241 });
        var gate = new BrowseOtherGate(new Access(browseOther), new SafeSiteSettings(settings, NullLogger<SafeSiteSettings>.Instance));
        return new ScheduleItemChatSource(new OneItem(item), gate, new KeyLocalizer());
    }

    [Fact]
    public async Task Another_kingdoms_item_is_not_copied_when_browsing_other_kingdoms_is_closed()
    {
        Assert.Null(await Source(browseOther: false, KvkItem(1234)).BuildAsync("kvk:1234:1:2", Context, default));
    }

    [Fact]
    public async Task Another_kingdoms_item_is_copied_when_browsing_is_open()
    {
        Assert.NotNull(await Source(browseOther: true, KvkItem(1234)).BuildAsync("kvk:1234:1:2", Context, default));
    }

    [Fact]
    public async Task The_home_kingdoms_item_and_an_item_of_no_kingdom_are_copied_even_when_browsing_is_closed()
    {
        Assert.NotNull(await Source(browseOther: false, KvkItem(1241)).BuildAsync("kvk:1241:1:2", Context, default));
        Assert.NotNull(await Source(browseOther: false, KvkItem(null)).BuildAsync("reset:20261214", Context, default));
    }

    [Fact]
    public void A_day_is_in_the_window_only_within_the_schedule_window_of_today()
    {
        var today = new DateOnly(2026, 12, 14);
        Assert.True(ScheduleDayChatSource.InWindow(today, today, 60));
        Assert.True(ScheduleDayChatSource.InWindow(today.AddDays(60), today, 60));
        Assert.True(ScheduleDayChatSource.InWindow(today.AddDays(-60), today, 60));
        Assert.False(ScheduleDayChatSource.InWindow(today.AddDays(61), today, 60));
        Assert.False(ScheduleDayChatSource.InWindow(DateOnly.MaxValue, today, 60));
        Assert.False(ScheduleDayChatSource.InWindow(DateOnly.MinValue, today, 60));
    }

    [Theory]
    [InlineData("9999-12-31")]
    [InlineData("0001-01-01")]
    [InlineData("2027-06-01")]
    public async Task A_day_outside_the_window_is_a_404_and_runs_no_query(string key)
    {
        // OneItem.GetAsync throws, so a null here also proves no schedule query ran.
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
        var source = new ScheduleDayChatSource(new OneItem(KvkItem(null)), new CatalogSettings(), time, new KeyLocalizer());
        Assert.Null(await source.BuildAsync(key, Context, default));
    }
}
