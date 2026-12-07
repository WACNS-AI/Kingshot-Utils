using Kingshot_Utils.Data;
using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.History;

/// <summary>The Admin → History counts are kept for <see cref="SiteSettings.HistoryCountsCacheSeconds"/> and dropped when the snapshots change.</summary>
public sealed class HistoryCountsCacheTests : IDisposable
{
    private readonly SiteFactory _site = new();
    private IMySqlDb Db => _site.Services.GetRequiredService<IMySqlDb>();
    private ISiteSettingsService Settings => _site.Services.GetRequiredService<ISiteSettingsService>();

    public void Dispose() => _site.Dispose();

    private async Task SetSecondsAsync(int seconds) =>
        await Settings.SaveAsync((await Settings.GetAsync()) with { HistoryCountsCacheSeconds = seconds });

    private Task AddDayAsync(int uid) => HistoryStoreTests.SeedPlayer(Db, uid, HistorySite.Today, 100, gid: uid);

    private HistoryStore Store(FakeTimeProvider clock) => new(Db, new SummaryCache(clock), Settings);

    [Fact]
    public async Task Counts_are_served_from_the_cache_within_the_lifetime_and_recounted_after_it()
    {
        var clock = new FakeTimeProvider();
        var store = Store(clock);
        await AddDayAsync(1);
        Assert.Equal(1, (await store.CountsAsync(default)).Players);

        await AddDayAsync(2);
        clock.Advance(TimeSpan.FromSeconds(299));
        Assert.Equal(1, (await store.CountsAsync(default)).Players);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(2, (await store.CountsAsync(default)).Players);
    }

    [Fact]
    public async Task Cancelling_one_caller_does_not_cancel_the_count_another_is_waiting_for()
    {
        var clock = new FakeTimeProvider();
        var store = Store(clock);
        await AddDayAsync(1);
        await store.CountsAsync(default); // warms the settings read
        clock.Advance(TimeSpan.FromSeconds(301)); // the cached count has expired, so the next caller starts the shared count

        // No race on how fast the database answers: one caller starts the shared count, and a caller whose token is already
        // cancelled stops waiting at once. The count runs on no caller's token, so the first still gets its answer.
        var other = store.CountsAsync(default);
        using var gone = new CancellationTokenSource();
        await gone.CancelAsync();
        var cancelled = store.CountsAsync(gone.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);
        Assert.Equal(1, (await other).Players);
    }

    [Fact]
    public async Task The_lifetime_is_the_admin_setting()
    {
        await SetSecondsAsync(10);
        var clock = new FakeTimeProvider();
        var store = Store(clock);
        await AddDayAsync(1);
        await store.CountsAsync(default);
        await AddDayAsync(2);

        clock.Advance(TimeSpan.FromSeconds(11));

        Assert.Equal(2, (await store.CountsAsync(default)).Players);
    }

    [Fact]
    public async Task Zero_seconds_counts_afresh_every_time()
    {
        await SetSecondsAsync(0);
        var store = Store(new FakeTimeProvider());
        await AddDayAsync(1);
        Assert.Equal(1, (await store.CountsAsync(default)).Players);

        await AddDayAsync(2);

        Assert.Equal(2, (await store.CountsAsync(default)).Players);
    }

    [Fact]
    public async Task A_snapshot_write_drops_the_cached_counts()
    {
        var history = _site.Services.GetRequiredService<HistoryStore>();
        Assert.Equal(0, (await history.CountsAsync(default)).Players);

        await _site.Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(
                new StoredCopy(
                    "player:governor:183828662",
                    TestFixtures.Read("player_full.json"),
                    MightPulseStatus.Ok,
                    new DateTimeOffset(2026, 11, 14, 0, 30, 0, TimeSpan.Zero),
                    0,
                    null,
                    null
                )
            );

        Assert.Equal(1, (await history.CountsAsync(default)).Players);
    }

    [Fact]
    public async Task A_prune_drops_the_cached_counts()
    {
        var history = _site.Services.GetRequiredService<HistoryStore>();
        await AddDayAsync(1);
        Assert.Equal(1, (await history.CountsAsync(default)).Players);

        await history.PruneAsync(HistorySite.Today.AddDays(1), default);

        Assert.Equal(0, (await history.CountsAsync(default)).Players);
    }

    [Fact]
    public async Task A_data_reset_drops_the_cached_counts()
    {
        var history = _site.Services.GetRequiredService<HistoryStore>();
        await AddDayAsync(1);
        Assert.Equal(1, (await history.CountsAsync(default)).Players);

        var reset = _site.Services.GetRequiredService<DataReset>();
        Assert.True(await reset.TryStartAsync([DataGroup.GameData], "owner"));
        await reset.Completion.WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(0, (await history.CountsAsync(default)).Players);
    }
}
