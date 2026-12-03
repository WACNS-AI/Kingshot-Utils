using Kingshot_Utils.Data;
using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.Search;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Data;

public class DataResetTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly DataGroup[] AllGroups = [DataGroup.GameData, DataGroup.Logs, DataGroup.GiftCodes, DataGroup.Events];

    /// <summary>One row in a table of each group and in the kept set that "All" must leave alone.</summary>
    private static async Task SeedAsync(IMySqlDb db)
    {
        await db.ExecuteAsync(
            "INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc) VALUES ('alliance:1:A', 'alliance', '{}', 'Ok', UTC_TIMESTAMP(6))"
        );
        await db.ExecuteAsync("INSERT INTO search_players (governor_id, nick_name, updated_utc) VALUES (1, 'Seed', UTC_TIMESTAMP(6))");
        await db.ExecuteAsync(
            "INSERT INTO request_log (utc, method, path, status, duration_ms, device) VALUES (UTC_TIMESTAMP(6), 'GET', '/', 200, 1, 'desktop')"
        );
        await db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, origin) VALUES ('SEED1', 'active', UTC_TIMESTAMP(6), 'owner')"
        );
        await db.ExecuteAsync(
            """
            INSERT INTO events (code, type_id, starts_utc, deadline_utc, ends_utc, created_utc)
            VALUES ('SEEDEVENT1', (SELECT MIN(id) FROM event_types), UTC_TIMESTAMP(6), UTC_TIMESTAMP(6), UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))
            """
        );
        await db.ExecuteAsync("UPDATE gift_redeem_state SET pause_reason = 'x' WHERE id = 1");

        await db.ExecuteAsync(
            "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (7, 'Member', REPEAT('a', 32), UTC_TIMESTAMP(6))"
        );
        await db.ExecuteAsync(
            "INSERT INTO user_plans (user_id, plan_id, starts_utc) VALUES (7, (SELECT MIN(id) FROM plans), UTC_TIMESTAMP(6))"
        );
        await db.ExecuteAsync(
            "INSERT INTO gift_code_players (governor_id, source, created_utc, updated_utc) VALUES ('123', 'self', UTC_TIMESTAMP(6), UTC_TIMESTAMP(6))"
        );
        await db.ExecuteAsync("INSERT INTO watchlist (kind, governor_id, added_utc) VALUES ('player', 5, UTC_TIMESTAMP(6))");
        await db.ExecuteAsync("INSERT INTO player_removals (governor_id, removed_utc) VALUES ('999', UTC_TIMESTAMP(6))");
    }

    private static Task<long> Count(IMySqlDb db, string table) => db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM `{table}`");

    [Fact]
    public async Task Every_table_is_classified()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var actual = (
            await db.QueryAsync<string>(
                "SELECT TABLE_NAME FROM information_schema.TABLES WHERE TABLE_SCHEMA = DATABASE() AND TABLE_TYPE = 'BASE TABLE' AND TABLE_NAME <> 'schema_migrations'"
            )
        ).ToList();

        var grouped = DataGroups.Tables.Values.SelectMany(t => t).Concat(DataGroups.Kept).ToList();
        Assert.Equal(grouped.Count, grouped.Distinct().Count()); // no table in two places
        Assert.Empty(actual.Except(grouped)); // a table nobody classified
        Assert.Empty(grouped.Except(actual)); // a classified table that does not exist
    }

    [Fact]
    public async Task All_clears_every_group_and_keeps_members_and_setup()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var reset = f.Services.GetRequiredService<DataReset>();
        await SeedAsync(db);
        Assert.Equal(1, await Count(db, "stored_resources"));

        Assert.True(await reset.TryStartAsync(AllGroups, "owner"));
        await reset.Completion.WaitAsync(Patience);

        var status = await reset.StatusAsync();
        Assert.Equal("Done", status.State);
        Assert.Equal(status.TablesTotal, status.TablesDone);
        foreach (
            var table in DataGroups
                .Tables.Values.SelectMany(t => t)
                .Where(t => t is not ("gift_redeem_state" or "search_rebuild_state" or "audit_log"))
        )
            Assert.Equal(0, await Count(db, table));

        foreach (var table in new[] { "users", "user_plans", "gift_code_players", "watchlist", "player_removals" })
            Assert.Equal(1, await Count(db, table));
        Assert.True(await Count(db, "plans") > 0);
        Assert.True(await Count(db, "event_types") > 0);

        Assert.Equal("Idle", await db.ExecuteScalarAsync<string>("SELECT state FROM search_rebuild_state WHERE id = 1"));
        Assert.Equal(0, await db.ExecuteScalarAsync<long>("SELECT stop_requested FROM search_rebuild_state WHERE id = 1"));
        Assert.Null(await db.ExecuteScalarAsync<string>("SELECT pause_reason FROM gift_redeem_state WHERE id = 1"));
        Assert.Equal(1, await Count(db, "gift_redeem_state"));

        var audit = await db.QueryAsync<string>("SELECT details FROM audit_log");
        var line = Assert.Single(audit);
        Assert.Contains("GameData", line);
        Assert.Contains("Logs", line);
        Assert.Contains("GiftCodes", line);
        Assert.Contains("Events", line);
    }

    [Theory]
    [InlineData(DataGroup.GameData)]
    [InlineData(DataGroup.Logs)]
    [InlineData(DataGroup.GiftCodes)]
    [InlineData(DataGroup.Events)]
    public async Task One_group_leaves_the_others_alone(DataGroup group)
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var reset = f.Services.GetRequiredService<DataReset>();
        await SeedAsync(db);

        Assert.True(await reset.TryStartAsync([group], "owner"));
        await reset.Completion.WaitAsync(Patience);

        var probes = new Dictionary<DataGroup, string>
        {
            [DataGroup.GameData] = "stored_resources",
            [DataGroup.Logs] = "request_log",
            [DataGroup.GiftCodes] = "gift_codes",
            [DataGroup.Events] = "events",
        };
        foreach (var (g, table) in probes)
            Assert.Equal(g == group ? 0 : 1, await Count(db, table));
        Assert.Equal(1, await Count(db, "users"));
    }

    [Fact]
    public async Task Refuses_while_a_search_rebuild_runs()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var reset = f.Services.GetRequiredService<DataReset>();
        await db.ExecuteAsync(
            "UPDATE search_rebuild_state SET state = 'Running', lease_token = 'abc', lease_until_utc = UTC_TIMESTAMP(6) + INTERVAL 1 HOUR WHERE id = 1"
        );
        await SeedAsync(db);

        Assert.False(await reset.TryStartAsync(AllGroups, "owner"));

        Assert.False(await reset.IsRunningAsync()); // it let go of its own lease again
        Assert.Equal(1, await Count(db, "stored_resources"));
        await db.ExecuteAsync("UPDATE search_rebuild_state SET state = 'Idle', lease_token = NULL, lease_until_utc = NULL WHERE id = 1");
        Assert.True(await reset.TryStartAsync(AllGroups, "owner")); // and a later start works
        await reset.Completion.WaitAsync(Patience);
    }

    [Fact]
    public async Task Second_start_while_running_is_refused()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var reset = f.Services.GetRequiredService<DataReset>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reset.BeforeTable = (_, ct) => gate.Task.WaitAsync(ct);

        Assert.True(await reset.TryStartAsync([DataGroup.Events], "owner"));
        Assert.True(await reset.IsRunningAsync());
        Assert.False(await reset.TryStartAsync([DataGroup.Events], "owner")); // the double click
        Assert.False(await reset.TryStartAsync([DataGroup.Logs], "owner"));
        Assert.Equal("Running", (await reset.StatusAsync()).State);

        gate.SetResult();
        await reset.Completion.WaitAsync(Patience);
        Assert.Equal("Done", (await reset.StatusAsync()).State);
        Assert.False(await reset.IsRunningAsync());
        Assert.Equal(1, await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM audit_log WHERE action = 'admin.data.reset'"));
    }

    [Fact]
    public async Task Startup_puts_back_a_seed_row_a_stopped_wipe_left_out()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var reset = f.Services.GetRequiredService<DataReset>();
        await db.ExecuteAsync("DELETE FROM search_rebuild_state");
        await db.ExecuteAsync("DELETE FROM gift_redeem_state");

        await reset.StartAsync(CancellationToken.None);
        await reset.StartAsync(CancellationToken.None); // a row already there stays as it is

        Assert.Equal("Idle", await db.ExecuteScalarAsync<string>("SELECT state FROM search_rebuild_state WHERE id = 1"));
        Assert.Equal(1, await Count(db, "gift_redeem_state"));
        Assert.True(await f.Services.GetRequiredService<SearchRebuildJob>().TryStartAsync());
    }

    [Fact]
    public async Task Nothing_chosen_does_nothing()
    {
        using var f = new SiteFactory();
        var reset = f.Services.GetRequiredService<DataReset>();
        Assert.False(await reset.TryStartAsync([], "owner"));
        Assert.Equal("Idle", (await reset.StatusAsync()).State);
    }

    [Fact]
    public async Task Sizes_cover_every_group()
    {
        using var f = new SiteFactory();
        var sizes = await f.Services.GetRequiredService<DataReset>().SizesAsync();
        Assert.Equal(4, sizes.Count);
        Assert.All(sizes.Values, s => Assert.True(s.Bytes >= 0 && s.Rows >= 0));
    }

    [Fact]
    public async Task Reset_reports_a_lock_wait_instead_of_hanging()
    {
        using var f = new SiteFactory();
        var reset = f.Services.GetRequiredService<DataReset>();

        // Another session holds a read lock on the first table of the group: the wipe must give up on it, not wait forever.
        await using var holder = new MySqlConnection(f.DefaultConnectionString);
        await holder.OpenAsync();
        await using (var locking = new MySqlCommand("LOCK TABLES stored_resources READ", holder))
            await locking.ExecuteNonQueryAsync();
        try
        {
            Assert.True(await reset.TryStartAsync([DataGroup.GameData], "owner"));
            // The wipe gives up after its 10 s lock wait; the cap is generous so a slow runner fails only on a real hang.
            await reset.Completion.WaitAsync(TimeSpan.FromSeconds(90));

            var status = await reset.StatusAsync();
            Assert.Equal("Failed", status.State);
            Assert.Contains("stored_resources", status.Error);
        }
        finally
        {
            await using var unlock = new MySqlCommand("UNLOCK TABLES", holder);
            await unlock.ExecuteNonQueryAsync();
        }
    }
}
