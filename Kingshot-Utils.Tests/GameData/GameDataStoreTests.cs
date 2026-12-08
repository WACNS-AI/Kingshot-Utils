using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.GameData;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.GameData;

public sealed class GameDataStoreTests
{
    private sealed class Capture : IDomainEventPublisher
    {
        public List<GameTableChanged> Changes { get; } = [];

        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : IDomainEvent
        {
            if (e is GameTableChanged c)
                Changes.Add(c);
            return Task.CompletedTask;
        }
    }

    private static GameTableDraft Draft(string slug, params (string Key, long Value)[] rows) =>
        new(
            slug,
            new Dictionary<string, string> { ["en"] = "Test" },
            null,
            [new("n", GameColumnTypes.Long)],
            "src",
            null,
            new DateOnly(2026, 12, 1),
            null,
            5,
            rows.Select(r => new GameRowDraft(r.Key, new Dictionary<string, object?> { ["n"] = r.Value })).ToList()
        );

    [Fact]
    public async Task TheSeederFillsTheAdvisorTablesOnStartAndIGameDataReadsThem()
    {
        using var f = new SiteFactory();
        var data = f.Services.GetRequiredService<IGameData>();
        var row = await data.RowAsync(GameTables.BuildingCosts, "townCenter:26");
        Assert.Equal(21_000_000L, row!.Long("stone"));
        Assert.Null(await data.RowAsync(GameTables.BuildingCosts, "townCenter:99"));
        Assert.Null(await data.RowAsync("no-such-table", "x"));
        var (text, url, checkedOn) = await data.SourceOfAsync(GameTables.BuildingCosts);
        Assert.Equal("Kingshot Database building tables", text);
        Assert.NotNull(url);
        Assert.Equal(new DateOnly(2026, 11, 27), checkedOn);
        Assert.Equal((null, null, null), await data.SourceOfAsync("no-such-table"));
        Assert.Equal(5, (await data.GetAsync(GameTables.KvkPrepDays))!.Rows.Count);
    }

    [Fact]
    public async Task ASecondSeedRunNeverOverwritesAnEditOrBringBackAChangedRow()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var store = f.Services.GetRequiredService<GameDataStore>();
        var table = (await store.LoadAsync(GameTables.BuildingCosts))!;
        var edited = new GameTableDraft(
            table.Slug,
            table.Names,
            table.Descriptions,
            table.Columns,
            table.SourceText,
            table.SourceUrl,
            table.CheckedOn,
            table.LicenseNote,
            table.SortOrder,
            [
                new GameRowDraft(
                    "townCenter:26",
                    new Dictionary<string, object?>
                    {
                        ["building"] = "townCenter",
                        ["level"] = 26,
                        ["seconds"] = 1,
                    }
                ),
            ]
        );
        await store.SaveAsync(edited, "owner");

        var seeder = f.Services.GetServices<IHostedService>().OfType<GameDataSeeder>().Single();
        Assert.Empty(await seeder.RunAsync(CancellationToken.None));

        var after = (await store.LoadAsync(GameTables.BuildingCosts))!;
        Assert.Single(after.Rows);
        Assert.Null(after.Row("townCenter:26")!.Long("bread")); // missing stays missing: the UI hides it
        Assert.True(await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crawl_state WHERE name = 'gamedata.seeded.building-costs'") > 0);
    }

    [Fact]
    public async Task ASeedForANewTableIsWrittenOnceAndAnEventDropsTheCache()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var store = new GameDataStore(db, clock);
        var events = new Capture();
        var seeder = new GameDataSeeder(
            store,
            [new OneSeed(Draft("extra", ("a", 1)))],
            db,
            events,
            f.Services.GetRequiredService<ISettings>(),
            clock,
            NullLogger<GameDataSeeder>.Instance
        );
        Assert.Equal(["extra"], await seeder.RunAsync(CancellationToken.None));
        Assert.Empty(await seeder.RunAsync(CancellationToken.None));
        Assert.Equal("extra", Assert.Single(events.Changes).Slug);

        var service = new GameDataService(store);
        Assert.Equal(1L, (await service.RowAsync("extra", "a"))!.Long("n"));
        await store.SaveAsync(Draft("extra", ("a", 2)), "owner");
        Assert.Equal(1L, (await service.RowAsync("extra", "a"))!.Long("n")); // still the cached copy
        await service.HandleAsync(new GameTableChanged("extra", clock.GetUtcNow().UtcDateTime), CancellationToken.None);
        Assert.Equal(2L, (await service.RowAsync("extra", "a"))!.Long("n"));
    }

    [Fact]
    public async Task SavingWritesOneHistoryLinePerAddedChangedAndRemovedRowAndPurgeKeepsTheRecent()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var store = new GameDataStore(db, clock);
        await store.SaveAsync(Draft("hist", ("a", 1), ("b", 2)), "owner"); // 2 added
        await store.SaveAsync(Draft("hist", ("a", 1), ("b", 3)), "owner"); // b changed, a unchanged
        clock.Advance(TimeSpan.FromDays(1));
        await store.SaveAsync(Draft("hist", ("b", 3)), "owner"); // a removed

        var loaded = (await store.LoadAsync("hist"))!;
        Assert.Equal(["b"], loaded.Rows.Select(r => r.RowKey));
        Assert.Equal(
            4,
            await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM game_row_history h JOIN game_tables t ON t.id = h.table_id WHERE t.slug = 'hist'"
            )
        );
        Assert.Equal(
            1,
            await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM game_row_history h WHERE h.new_json IS NULL AND h.row_key = 'a'")
        );

        clock.Advance(TimeSpan.FromDays(40));
        await store.PurgeHistoryAsync(40); // the three lines of day 0 are 41 days old; the removal on day 1 is exactly 40 days old and stays
        Assert.Equal(
            1,
            await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM game_row_history h JOIN game_tables t ON t.id = h.table_id WHERE t.slug = 'hist'"
            )
        );
    }

    [Fact]
    public async Task AKeyThatOnlyChangesCaseUpdatesItsRowInsteadOfDeletingIt()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var store = new GameDataStore(db, new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero)));
        await store.SaveAsync(Draft("casey", ("Abc", 1)), "owner");
        await store.SaveAsync(Draft("casey", ("abc", 2)), "owner");

        var row = Assert.Single((await store.LoadAsync("casey"))!.Rows);
        Assert.Equal("abc", row.RowKey);
        Assert.Equal(2L, row.Long("n"));
        Assert.Equal(
            0,
            await db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM game_row_history h JOIN game_tables t ON t.id = h.table_id WHERE t.slug = 'casey' AND h.new_json IS NULL"
            )
        );
        await Assert.ThrowsAsync<ArgumentException>(() => store.SaveAsync(Draft("casey", ("x", 1), ("X", 2)), "owner"));
    }

    [Fact]
    public async Task ATableLargerThanOneStatementKeepsEveryRowItsPositionAndItsHistoryOrder()
    {
        // Rows and history lines are written several hundred to a statement (GameDataStore.RowsPerStatement); 1,203 rows
        // need three statements with a part-filled last one, and the second save removes more rows than one statement holds.
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var store = new GameDataStore(db, new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero)));
        var all = Enumerable.Range(0, 1203).Select(i => ($"row-{i:0000}", (long)i)).ToArray();
        await store.SaveAsync(Draft("big", all), "owner");

        var loaded = (await store.LoadAsync("big"))!;
        Assert.Equal(all.Select(r => r.Item1), loaded.Rows.Select(r => r.RowKey));
        Assert.Equal(Enumerable.Range(0, 1203), loaded.Rows.Select(r => r.Position));
        Assert.Equal(all.Select(r => (long?)r.Item2), loaded.Rows.Select(r => r.Long("n")));
        var added = await db.QueryAsync<string>(
            "SELECT h.row_key FROM game_row_history h JOIN game_tables t ON t.id = h.table_id WHERE t.slug = 'big' ORDER BY h.id"
        );
        Assert.Equal(all.Select(r => r.Item1), added); // one line per row, in the draft's order

        // Keep the last 100 in reverse order, change one of them, add one: 1,103 removed, 1 changed, 1 added.
        var kept = all[^100..].Reverse().Select(r => r.Item1 == "row-1202" ? (r.Item1, -1L) : r).Append(("new", 7L)).ToArray();
        await store.SaveAsync(Draft("big", kept), "owner");

        loaded = (await store.LoadAsync("big"))!;
        Assert.Equal(kept.Select(r => r.Item1), loaded.Rows.Select(r => r.RowKey));
        Assert.Equal(kept.Select(r => (long?)r.Item2), loaded.Rows.Select(r => r.Long("n")));
        var second = await db.QueryAsync<(string Key, bool Added, bool Removed)>(
            "SELECT h.row_key, h.old_json IS NULL, h.new_json IS NULL FROM game_row_history h JOIN game_tables t ON t.id = h.table_id "
                + "WHERE t.slug = 'big' ORDER BY h.id LIMIT 100000 OFFSET 1203"
        );
        Assert.Equal(1105, second.Count);
        Assert.Equal(("row-1202", false, false), second[0]); // the changed row comes first: it is first in the draft
        Assert.Equal(("new", true, false), second[1]);
        Assert.All(second.Skip(2), line => Assert.True(line.Removed));
        Assert.Equal(all[..1103].Select(r => r.Item1).Order(), second.Skip(2).Select(line => line.Key).Order());
    }

    private sealed class OneSeed(GameTableDraft draft) : IGameTableSeedSource
    {
        public IEnumerable<GameTableDraft> Seeds() => [draft];
    }
}
