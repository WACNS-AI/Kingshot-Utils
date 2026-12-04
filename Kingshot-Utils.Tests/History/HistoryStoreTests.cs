using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.History;

public class HistoryStoreTests : IClassFixture<SiteFactory>
{
    private readonly SiteFactory _f;
    private readonly IMySqlDb _db;
    private readonly HistoryStore _store;

    public HistoryStoreTests(SiteFactory f)
    {
        _f = f;
        _db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (var t in SnapshotRecorderTests.Tables)
            _db.ExecuteAsync($"DELETE FROM {t}").GetAwaiter().GetResult();
        _store = f.Services.GetRequiredService<HistoryStore>();
    }

    private static DateOnly D(int month, int day) => new(2026, month, day);

    internal static Task SeedPlayer(
        IMySqlDb db,
        long uid,
        DateOnly day,
        long? power,
        long? aid = null,
        string? tag = null,
        long? gid = null,
        string? name = null
    ) =>
        db.ExecuteAsync(
            "INSERT INTO player_snapshots (uid, day, governor_id, nick_name, alliance_aid, alliance_tag, power, data_utc) "
                + "VALUES (@uid, @day, @gid, @name, @aid, @tag, @power, @day)",
            new
            {
                uid,
                day = day.ToDateTime(TimeOnly.MinValue),
                gid,
                name,
                aid,
                tag,
                power,
            }
        );

    internal static Task SeedAlliance(IMySqlDb db, long aid, DateOnly day, string tag, long? power, int kid = 1241, string? name = null) =>
        db.ExecuteAsync(
            "INSERT INTO alliance_snapshots (aid, day, kid, tag, name, power, data_utc) VALUES (@aid, @day, @kid, @tag, @name, @power, @day)",
            new
            {
                aid,
                day = day.ToDateTime(TimeOnly.MinValue),
                kid,
                tag,
                name,
                power,
            }
        );

    internal static async Task SeedRoster(IMySqlDb db, long aid, DateOnly day, bool complete, params long[] uids)
    {
        foreach (var uid in uids)
            await db.ExecuteAsync(
                "INSERT INTO alliance_roster_days (aid, day, uid) VALUES (@aid, @day, @uid)",
                new
                {
                    aid,
                    day = day.ToDateTime(TimeOnly.MinValue),
                    uid,
                }
            );
        if (complete)
            await db.ExecuteAsync(
                "INSERT INTO alliance_roster_complete (aid, day, data_utc) VALUES (@aid, @day, @day)",
                new { aid, day = day.ToDateTime(TimeOnly.MinValue) }
            );
    }

    [Fact]
    public async Task Player_series_is_oldest_first_from_the_given_day()
    {
        await SeedPlayer(_db, 7, D(11, 3), 300, gid: 70);
        await SeedPlayer(_db, 7, D(11, 1), 100, gid: 70);
        await SeedPlayer(_db, 7, D(10, 1), 1, gid: 70);
        await SeedPlayer(_db, 8, D(11, 2), 999);

        var days = await _store.PlayerAsync(7, D(11, 1), default);

        Assert.Equal([D(11, 1), D(11, 3)], days.Select(d => d.Day));
        Assert.Equal([100L, 300L], days.Select(d => d.Power!.Value));
        Assert.Equal(7L, await _store.UidOfGovernorAsync(70, default));
        Assert.Null(await _store.UidOfGovernorAsync(71, default));
    }

    [Fact]
    public async Task Series_follows_aid_across_a_tag_change()
    {
        await SeedAlliance(_db, 9, D(11, 1), "OLD", 10);
        await SeedAlliance(_db, 9, D(11, 10), "NEW", 20);

        Assert.Equal(9L, await _store.AidOfAsync(1241, "OLD", default));
        Assert.Equal(9L, await _store.AidOfAsync(1241, "NEW", default));
        Assert.Null(await _store.AidOfAsync(1241, "old", default));
        var days = await _store.AllianceAsync(9, D(11, 1), default);
        Assert.Equal(["OLD", "NEW"], days.Select(d => d.Tag));
    }

    [Fact]
    public async Task Roster_changes_skip_days_without_a_complete_roster()
    {
        await SeedRoster(_db, 5, D(11, 1), true, 1, 2);
        await SeedRoster(_db, 5, D(11, 2), false, 1);
        await SeedRoster(_db, 5, D(11, 3), true, 1, 2, 3);

        var days = await _store.RosterDaysAsync(5, D(11, 1), default);

        Assert.Equal([D(11, 1), D(11, 3)], days.Select(d => d.Day));
        Assert.Equal([1L, 2L, 3L], days[1].Members.Order());
    }

    [Fact]
    public async Task Member_power_groups_by_uid()
    {
        await SeedPlayer(_db, 1, D(11, 1), 10, aid: 5);
        await SeedPlayer(_db, 1, D(11, 2), 11, aid: 5);
        await SeedPlayer(_db, 2, D(11, 2), 20, aid: 5);
        await SeedPlayer(_db, 3, D(11, 2), 30, aid: 6);

        var byUid = await _store.MemberPowerAsync(5, D(11, 1), default);

        Assert.Equal([1L, 2L], byUid.Keys.Order());
        Assert.Equal([10L, 11L], byUid[1].Select(p => p.Value!.Value));
    }

    [Fact]
    public async Task Kingdom_series_reads_power_and_players()
    {
        await _db.ExecuteAsync(
            "INSERT INTO kingdom_snapshots (kid, day, power, player_count, data_utc) VALUES (1241, '2026-11-02', 5, 9, '2026-11-02')"
        );

        var k = Assert.Single(await _store.KingdomAsync(1241, D(11, 1), default));
        Assert.Equal((D(11, 2), 5L, 9L), (k.Day, k.Power!.Value, k.PlayerCount!.Value));
    }

    [Fact]
    public async Task Prune_deletes_only_older_days()
    {
        await SeedPlayer(_db, 1, D(10, 1), 10);
        await SeedPlayer(_db, 1, D(11, 1), 10);
        await SeedAlliance(_db, 5, D(10, 1), "A", 1);
        await SeedRoster(_db, 5, D(10, 1), true, 1);
        await _db.ExecuteAsync("INSERT INTO kingdom_snapshots (kid, day, data_utc) VALUES (1, '2026-10-01', '2026-10-01')");

        var deleted = await _store.PruneAsync(D(10, 15), default);

        Assert.Equal(5, deleted);
        Assert.Equal(1, await _db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM player_snapshots"));
    }

    [Fact]
    public async Task Owner_can_edit_history_settings_within_bounds()
    {
        var admin = await AdminSession.SignedInAsync(_f);
        var page = await admin.GetAsync("/admin/history");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("data-history-settings", await page.Content.ReadAsStringAsync());
        Assert.NotEqual(HttpStatusCode.OK, (await new AdminSession(_f).GetAsync("/admin/history")).StatusCode);

        var form = new Dictionary<string, string>
        {
            ["SnapshotJobEnabled"] = "true",
            ["SnapshotHourUtc"] = "3",
            ["SnapshotRetentionDays"] = "100",
            ["DepartedTrackDays"] = "20",
            ["InactiveDays"] = "10",
            ["HistoryBaselineToleranceDays"] = "2",
            ["QuietMembersDays"] = "14",
        };
        var bad = await admin.PostFormAsync("/admin/history", "/admin/history/settings", new(form) { ["InactiveDays"] = "1" });
        Assert.Equal(HttpStatusCode.OK, bad.StatusCode);
        Assert.Contains("data-admin-errors=\"InactiveDays\"", await bad.Content.ReadAsStringAsync());

        var ok = await admin.PostFormAsync("/admin/history", "/admin/history/settings", form);
        Assert.Contains("done=saved", ok.Headers.Location!.OriginalString);
        var s = await _f.Services.GetRequiredService<ISiteSettingsService>().GetAsync();
        Assert.Equal(14, s.QuietMembersDays);
        Assert.Equal(
            (true, 3, 100, 20, 10, 2),
            (
                s.SnapshotJobEnabled,
                s.SnapshotHourUtc,
                s.SnapshotRetentionDays,
                s.DepartedTrackDays,
                s.InactiveDays,
                s.HistoryBaselineToleranceDays
            )
        );
    }
}
