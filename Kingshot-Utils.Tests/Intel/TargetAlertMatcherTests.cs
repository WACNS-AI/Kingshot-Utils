using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>
/// Target alerts against MySQL (run in CI): a stored change becomes one alert per target (the unique key stops a second), a move under the
/// percent is not an alert, and the daily kingdom power check alerts once per day and skips moves from before the member followed the kingdom.
/// </summary>
public sealed class TargetAlertMatcherTests
{
    private static IMySqlDb Db(SiteFactory f) => f.Services.GetRequiredService<IMySqlDb>();

    private static Task<long> NewUserAsync(IMySqlDb db, string name) =>
        db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES (@name, REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { name }
        );

    private static Task<long> NewChangeAsync(IMySqlDb db, long uid, string kind, DateOnly day, long delta, decimal pct) =>
        db.ExecuteScalarAsync<long>(
            "INSERT INTO change_events (entity_kind, entity_id, subject_uid, kind, day, delta, pct, detected_utc) VALUES ('player', @uid, 0, @kind, @day, @delta, @pct, UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new
            {
                uid,
                kind,
                day = day.ToDateTime(TimeOnly.MinValue),
                delta,
                pct,
            }
        );

    private static Task<long> AlertCountAsync(IMySqlDb db, long userId) =>
        db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM target_alerts WHERE user_id = @userId", new { userId });

    [Fact]
    public async Task A_change_on_a_followed_player_is_one_alert_and_a_small_move_is_none()
    {
        using var f = new SiteFactory();
        var db = Db(f);
        var userId = await NewUserAsync(db, "Follower");
        var store = new TargetStore(db, TimeProvider.System);
        Assert.NotNull(await store.InsertAsync(userId, TargetKeys.Normalise(TargetKind.Player, "77777")!, 9001, null, null, null, 10));
        var matcher = f.Services.GetRequiredService<TargetAlertMatcher>();
        matcher.Invalidate();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var now = DateTime.UtcNow;

        var big = await NewChangeAsync(db, 9001, ChangeKinds.PowerUp, today, 2_000_000, 10m);
        var recorded = new ChangeEventRecorded(big, ChangeKinds.Player, 9001, 0, ChangeKinds.PowerUp, 0, now);
        await matcher.HandleAsync(recorded, CancellationToken.None);
        await matcher.HandleAsync(recorded, CancellationToken.None);
        Assert.Equal(1, await AlertCountAsync(db, userId));
        Assert.Equal(big, await db.ExecuteScalarAsync<long>("SELECT event_id FROM target_alerts WHERE user_id = @userId", new { userId }));

        var small = await NewChangeAsync(db, 9001, ChangeKinds.PowerDown, today, -600_000, -1m);
        await matcher.HandleAsync(
            new ChangeEventRecorded(small, ChangeKinds.Player, 9001, 0, ChangeKinds.PowerDown, 0, now),
            CancellationToken.None
        );
        Assert.Equal(1, await AlertCountAsync(db, userId));
    }

    [Fact]
    public async Task The_kingdom_check_alerts_once_and_not_for_a_move_before_the_member_followed()
    {
        using var f = new SiteFactory();
        var db = Db(f);
        var early = await NewUserAsync(db, "Early");
        var late = await NewUserAsync(db, "Late");
        var store = new TargetStore(db, TimeProvider.System);
        var earlyTarget = (
            await store.InsertAsync(early, TargetKeys.Normalise(TargetKind.Kingdom, "1241")!, null, null, null, null, 10)
        )!.Value;
        Assert.NotNull(await store.InsertAsync(late, TargetKeys.Normalise(TargetKind.Kingdom, "1241")!, null, null, null, null, 10));
        await db.ExecuteAsync(
            "UPDATE user_targets SET created_utc = UTC_TIMESTAMP(6) - INTERVAL 10 DAY WHERE id = @earlyTarget",
            new { earlyTarget }
        );

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        foreach (var (day, power) in new[] { (today.AddDays(-2), 1_000_000_000L), (today.AddDays(-1), 1_100_000_000L) })
            await db.ExecuteAsync(
                "INSERT INTO kingdom_snapshots (kid, day, power, player_count, data_utc) VALUES (1241, @d, @p, 2000, @d)",
                new { d = day.ToDateTime(TimeOnly.MinValue), p = power }
            );

        var matcher = f.Services.GetRequiredService<TargetAlertMatcher>();
        await matcher.ScanKingdomsAsync(today, CancellationToken.None);
        Assert.Equal(0, await matcher.ScanKingdomsAsync(today, CancellationToken.None));

        Assert.Equal(1, await AlertCountAsync(db, early));
        Assert.Equal(0, await AlertCountAsync(db, late));
        Assert.Equal(10.00m, await db.ExecuteScalarAsync<decimal>("SELECT pct FROM target_alerts WHERE user_id = @early", new { early }));
    }

    [Fact]
    public async Task A_target_tracked_before_its_first_snapshot_is_alerted_once_the_snapshot_exists()
    {
        using var f = new SiteFactory();
        var db = Db(f);
        var userId = await NewUserAsync(db, "EarlyFollower");
        var store = new TargetStore(db, TimeProvider.System);
        Assert.NotNull(await store.InsertAsync(userId, TargetKeys.Normalise(TargetKind.Player, "88888")!, null, null, null, null, 10)); // no uid yet
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await db.ExecuteAsync(
            "INSERT INTO player_snapshots (uid, day, governor_id, nick_name, alliance_aid, alliance_tag, power, data_utc) VALUES (9101, @d, 88888, 'Late', NULL, NULL, 1, @d)",
            new { d = today.ToDateTime(TimeOnly.MinValue) }
        );
        var matcher = f.Services.GetRequiredService<TargetAlertMatcher>();
        matcher.Invalidate();

        var change = await NewChangeAsync(db, 9101, ChangeKinds.PowerUp, today, 2_000_000, 10m);
        await matcher.HandleAsync(new ChangeEventRecorded(change, ChangeKinds.Player, 9101, 0, ChangeKinds.PowerUp, 0, DateTime.UtcNow), CancellationToken.None);
        Assert.Equal(1, await AlertCountAsync(db, userId));
    }

    [Fact]
    public async Task Roster_alerts_past_the_cap_do_not_use_up_the_daily_push_allowance()
    {
        using var f = new SiteFactory();
        var db = Db(f);
        var userId = await NewUserAsync(db, "RosterFollower");
        var alerts = f.Services.GetRequiredService<TargetAlertStore>();
        var day = DateOnly.FromDateTime(DateTime.UtcNow);
        var target = await db.ExecuteScalarAsync<long>(
            "INSERT INTO user_targets (user_id, kind, target_key, kid, tag, alert_enabled, created_utc, updated_utc) VALUES (@userId, 'alliance', '1241/ZZZ', 1241, 'ZZZ', 1, UTC_TIMESTAMP(6), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { userId }
        );
        for (var i = 0; i < 6; i++)
        {
            var ev = await db.ExecuteScalarAsync<long>(
                "INSERT INTO change_events (entity_kind, entity_id, subject_uid, kind, day, detected_utc) VALUES ('alliance', 5, @i, 'member_joined', @day, UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
                new { i = i + 1, day = day.ToDateTime(TimeOnly.MinValue) }
            );
            await alerts.InsertEventAlertAsync(userId, target, ev, DateTime.UtcNow);
        }

        Assert.Equal(6, await alerts.CountPushedSinceAsync(userId, DateTime.UtcNow.Date, 10));
        Assert.Equal(2, await alerts.CountPushedSinceAsync(userId, DateTime.UtcNow.Date, 2));
    }
}
