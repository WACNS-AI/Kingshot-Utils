using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Search;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Privacy;

public class PlayerRemovalsTests
{
    internal const string Gid = "11111111";
    internal const string Uid = "99999999";

    internal static string PlayerJson(string name = "Hidden Hero") =>
        JsonSerializer.Serialize(
            new PlayerDto
            {
                GovernorId = long.Parse(Gid),
                Player = new PlayerBaseDto
                {
                    GovernorId = long.Parse(Gid),
                    Uid = long.Parse(Uid),
                    NickName = name,
                    Kid = 9,
                    Power = 123456,
                },
            },
            MightPulseJson.Options
        );

    internal static StoredCopy Copy(string key, string json) => new(key, json, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null);

    private static PlayerRemovals Removals(SiteFactory f) => f.Services.GetRequiredService<PlayerRemovals>();

    private static async Task<long> RequestAsync(SiteFactory f, string reason = "Please remove me") =>
        (await Removals(f).RequestAsync(Gid, "me@example.com", reason, "203.0.113.5", CancellationToken.None)).RequestId;

    [Fact]
    public async Task Filing_a_request_raises_RemovalRequested()
    {
        var received = new List<RemovalRequested>();
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddScoped<IDomainEventHandler<RemovalRequested>>(_ => new Handler(received))
        );

        var id = await RequestAsync(f);

        var e = Assert.Single(received);
        Assert.Equal(id, e.RequestId);
        Assert.Equal(Gid, e.GovernorId);
        Assert.Equal(DateTimeKind.Utc, e.OccurredUtc.Kind);
    }

    private sealed class Handler(List<RemovalRequested> received) : IDomainEventHandler<RemovalRequested>
    {
        public Task HandleAsync(RemovalRequested e, CancellationToken ct)
        {
            received.Add(e);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Accept_adds_to_list_and_deletes_stored_copies_and_search_rows()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<StoredResourceStore>();
        await store.SaveAsync(Copy("player:governor:" + Gid, PlayerJson()));
        await store.SaveAsync(Copy("player:uid:" + Uid, PlayerJson()));
        var search = f.Services.GetRequiredService<SearchIndex>();
        Assert.Single(await search.SearchPlayersAsync("Hidden Hero", 25));

        var id = await RequestAsync(f);
        Assert.True(await Removals(f).AcceptAsync(id, null, CancellationToken.None));

        Assert.Null(await store.GetAsync("player:governor:" + Gid));
        Assert.Null(await store.GetAsync("player:uid:" + Uid));
        Assert.Empty(await search.SearchPlayersAsync("Hidden Hero", 25));
        Assert.True(await Removals(f).IsRemovedAsync(Gid, null, CancellationToken.None));
        Assert.True(await Removals(f).IsRemovedAsync(null, Uid, CancellationToken.None));
        var removal = Assert.Single(await Removals(f).RemovedAsync(CancellationToken.None));
        Assert.Equal(Uid, removal.Uid);
    }

    [Fact]
    public async Task Accept_deletes_the_players_history()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(Copy("player:governor:" + Gid, PlayerJson()));
        await db.ExecuteAsync("DELETE FROM search_players"); // the uid must be found through the history alone
        await db.ExecuteAsync(
            "INSERT INTO player_snapshots (uid, day, governor_id, data_utc) VALUES (@uid, '2026-11-01', NULL, '2026-11-01')",
            new { uid = long.Parse(Uid) }
        );
        await db.ExecuteAsync(
            "INSERT INTO alliance_roster_days (aid, day, uid) VALUES (5, '2026-11-01', @uid), (5, '2026-11-01', 1)",
            new { uid = long.Parse(Uid) }
        );
        Assert.Equal(2, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_snapshots"));

        var id = await RequestAsync(f);
        Assert.True(await Removals(f).AcceptAsync(id, null, CancellationToken.None));

        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_snapshots"));
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM alliance_roster_days"));
        Assert.True(await Removals(f).IsRemovedAsync(null, Uid, CancellationToken.None));
    }

    [Fact]
    public async Task Accept_keeps_the_name_so_an_alliance_leader_can_still_be_hidden_after_the_copies_are_deleted()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(Copy("player:governor:" + Gid, PlayerJson("Hidden Hero")));
        await db.ExecuteAsync(
            "INSERT INTO player_snapshots (uid, day, governor_id, nick_name, data_utc) VALUES (@uid, '2026-11-01', @gid, 'Old Name', '2026-11-01')",
            new { uid = long.Parse(Uid), gid = long.Parse(Gid) }
        );

        Assert.True(await Removals(f).AcceptAsync(await RequestAsync(f), null, CancellationToken.None));

        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_snapshots"));
        var names = await f.Services.GetRequiredService<Kingshot_Utils.Features.History.HistoryStore>()
            .NamesOfGovernorsAsync([long.Parse(Gid)], CancellationToken.None);
        Assert.Contains("Hidden Hero", names);
    }

    [Fact]
    public async Task Accepting_closes_other_pending_requests_for_same_id()
    {
        using var f = new SiteFactory();
        var first = await RequestAsync(f, "first");
        var second = await RequestAsync(f, "second");
        Assert.Equal(2, (await Removals(f).PendingAsync(CancellationToken.None)).Count);

        await Removals(f).AcceptAsync(first, null, CancellationToken.None);

        Assert.Empty(await Removals(f).PendingAsync(CancellationToken.None));
        Assert.Equal("accepted", await Removals(f).StatusAsync(second, CancellationToken.None));
        Assert.False(await Removals(f).AcceptAsync(second, null, CancellationToken.None)); // already decided
    }

    [Fact]
    public async Task Reject_leaves_data_and_list_untouched()
    {
        using var f = new SiteFactory();
        var store = f.Services.GetRequiredService<StoredResourceStore>();
        await store.SaveAsync(Copy("player:governor:" + Gid, PlayerJson()));
        var id = await RequestAsync(f);

        Assert.True(await Removals(f).RejectAsync(id, null, CancellationToken.None));

        Assert.NotNull(await store.GetAsync("player:governor:" + Gid));
        Assert.Empty(await Removals(f).RemovedAsync(CancellationToken.None));
        Assert.Empty(await Removals(f).PendingAsync(CancellationToken.None));
        Assert.Equal("rejected", await Removals(f).StatusAsync(id, CancellationToken.None));
        Assert.False(await Removals(f).IsRemovedAsync(Gid, null, CancellationToken.None));
    }

    [Fact]
    public async Task Undo_lets_the_player_be_saved_again()
    {
        using var f = new SiteFactory();
        var id = await RequestAsync(f);
        await Removals(f).AcceptAsync(id, null, CancellationToken.None);
        Assert.True(await Removals(f).IsRemovedAsync(Gid, null, CancellationToken.None));

        Assert.True(await Removals(f).UndoAsync(Gid, CancellationToken.None));

        Assert.False(await Removals(f).IsRemovedAsync(Gid, null, CancellationToken.None));
        Assert.Empty(await Removals(f).RemovedAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Removed_set_cache_expires_after_60_seconds()
    {
        using var f = new SiteFactory();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var removals = new PlayerRemovals(db, clock, f.Services.GetRequiredService<IDomainEventPublisher>());
        Assert.False(await removals.IsRemovedAsync(Gid, null, CancellationToken.None)); // loads the empty list

        // Another node accepts: the row appears without this node clearing its copy.
        await db.ExecuteAsync(
            "INSERT INTO player_removals (governor_id, uid, removed_utc) VALUES (@Gid, NULL, UTC_TIMESTAMP(6))",
            new { Gid }
        );
        Assert.False(await removals.IsRemovedAsync(Gid, null, CancellationToken.None));

        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True(await removals.IsRemovedAsync(Gid, null, CancellationToken.None));
    }
}
