using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.History;

public class WatchlistStoreTests : IClassFixture<SiteFactory>
{
    private readonly IMySqlDb _db;
    private readonly WatchlistStore _store;

    public WatchlistStoreTests(SiteFactory f)
    {
        _db = f.Services.GetRequiredService<IMySqlDb>();
        _db.ExecuteAsync("DELETE FROM watchlist").GetAwaiter().GetResult();
        _store = f.Services.GetRequiredService<WatchlistStore>();
    }

    [Fact]
    public async Task Adding_twice_keeps_one_entry_and_fills_a_missing_id()
    {
        Assert.True(await _store.AddPlayerAsync(70, null, null));
        Assert.True(await _store.AddPlayerAsync(70, 7, 1));
        await _store.AddAllianceAsync(1241, "NAM", null, null);
        await _store.AddAllianceAsync(1241, "NAM", 125000066, null);
        await _store.AddAllianceAsync(1241, "nam", null, null); // tags are exact

        var list = await _store.ListAsync();

        Assert.Equal(3, list.Count);
        Assert.Equal((WatchKind.Alliance, "NAM", 125000066L), (list[0].Kind, list[0].Tag, list[0].Aid!.Value));
        var player = Assert.Single(list, e => e.Kind == WatchKind.Player);
        Assert.Equal((70L, 7L), (player.GovernorId!.Value, player.Uid!.Value));
    }

    [Fact]
    public async Task Remove_deletes_the_entry()
    {
        await _store.AddPlayerAsync(70, null, null);
        var id = Assert.Single(await _store.ListAsync()).Id;

        Assert.True(await _store.RemoveAsync(id));
        Assert.False(await _store.RemoveAsync(id));
        Assert.Empty(await _store.ListAsync());
    }

    [Fact]
    public async Task Removed_players_are_not_added()
    {
        await _db.ExecuteAsync("INSERT INTO player_removals (governor_id, uid, removed_utc) VALUES ('71', NULL, UTC_TIMESTAMP(6))");
        try
        {
            var store = new WatchlistStore(
                _db,
                TimeProvider.System,
                new Kingshot_Utils.Features.Privacy.PlayerPrivacy(new Kingshot_Utils.Features.SitePages.PlayerRemovals(_db, TimeProvider.System, new NoEvents()))
            );
            Assert.False(await store.AddPlayerAsync(71, null, null));
            Assert.Empty(await _store.ListAsync());
        }
        finally
        {
            await _db.ExecuteAsync("DELETE FROM player_removals WHERE governor_id = '71'");
        }
    }

    [Fact]
    public async Task Recent_returns_the_newest_entries_up_to_the_limit()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 20, 0, 0, 0, TimeSpan.Zero));
        var store = new WatchlistStore(_db, clock);
        for (var g = 1; g <= 5; g++)
        {
            await store.AddPlayerAsync(900 + g, null, null);
            clock.Advance(TimeSpan.FromMinutes(1));
        }

        var recent = await store.RecentAsync(2);

        Assert.Equal([904L, 905L], recent.Select(e => e.GovernorId!.Value).Order());
        Assert.True(recent[0].AddedUtc > recent[1].AddedUtc);
    }

    [Fact]
    public async Task Paged_list_is_bounded_per_kind_and_ordered_by_added()
    {
        for (var i = 1; i <= 7; i++)
            await _store.AddPlayerAsync(200 + i, null, null);
        await _store.AddAllianceAsync(1241, "NAM", null, null);
        await _store.AddAllianceAsync(1242, "ABC", null, null);
        var players = (await _store.ListAsync()).Where(e => e.Kind == WatchKind.Player).Select(e => e.Id).ToList();

        var page = await _store.ListPagedAsync(WatchKind.Player, PageRequest.From(2, 3));

        Assert.Equal(3, page.Items.Count);
        Assert.Equal(7, page.Total);
        Assert.Equal(players.Skip(3).Take(3), page.Items.Select(e => e.Id));
        Assert.Equal(2, (await _store.ListPagedAsync(WatchKind.Alliance, PageRequest.From(1, 3))).Total);
    }

    [Fact]
    public async Task Paged_list_past_the_end_returns_last_page()
    {
        for (var i = 1; i <= 7; i++)
            await _store.AddPlayerAsync(200 + i, null, null);

        var page = await _store.ListPagedAsync(WatchKind.Player, PageRequest.From(9, 3));

        Assert.Equal(3, page.Page);
        Assert.Single(page.Items);
    }

    private sealed class NoEvents : Kingshot_Utils.DomainEvents.IDomainEventPublisher
    {
        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : Kingshot_Utils.DomainEvents.IDomainEvent => Task.CompletedTask;
    }
}
