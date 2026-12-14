using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Insights;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>Change detection and the feed over the test database (needs MySQL).</summary>
public class ChangeDetectionJobTests : IClassFixture<SiteFactory>
{
    private sealed class Capture : IDomainEventPublisher
    {
        public List<ChangeEventRecorded> Recorded { get; } = [];

        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : IDomainEvent
        {
            if (e is ChangeEventRecorded r)
                Recorded.Add(r);
            return Task.CompletedTask;
        }
    }

    internal sealed class Privacy : IPlayerPrivacy
    {
        public HashSet<string> Uids { get; } = [];

        public ValueTask<bool> IsOptedOutAsync(PlayerRef who, CancellationToken ct = default) => new(who.Uid is { } u && Uids.Contains(u));

        public ValueTask<IReadOnlySet<string>> OptedOutGovernorIdsAsync(CancellationToken ct = default) =>
            new((IReadOnlySet<string>)new HashSet<string>());

        public ValueTask<IReadOnlyList<T>> FilterAsync<T>(
            IEnumerable<T> rows,
            Func<T, PlayerRef> who,
            PrivacySurface surface,
            CancellationToken ct = default
        ) => new((IReadOnlyList<T>)rows.Where(r => !(who(r).Uid is { } u && Uids.Contains(u))).ToList());

        public ValueTask<bool> MaskedAsync(PlayerRef who, PrivacySurface surface, CancellationToken ct = default) => new(false);

        public ValueTask<string> ModeAsync(PrivacySurface surface, CancellationToken ct = default) => new(PrivacyModes.Drop);
    }

    private sealed class Access(params string[] allowed) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) =>
            Task.FromResult<FeatureGate>(allowed.Contains(featureKey) ? new FeatureGate.Allowed() : new FeatureGate.NeedsSignIn());

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(allowed.Contains(featureKey));
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly D1 = new(2026, 12, 6);
    private static readonly DateOnly D2 = new(2026, 12, 7);

    private readonly IMySqlDb _db;
    private readonly ChangeStore _store;
    private readonly TestSettings _settings = new();
    private readonly Capture _events = new();
    private readonly Privacy _privacy = new();

    public ChangeDetectionJobTests(SiteFactory f)
    {
        _db = f.Services.GetRequiredService<IMySqlDb>();
        foreach (
            var t in new[] { "player_snapshots", "alliance_snapshots", "alliance_roster_days", "alliance_roster_complete", "change_events" }
        )
            _db.ExecuteAsync($"DELETE FROM {t}").GetAwaiter().GetResult();
        _db.ExecuteAsync("DELETE FROM crawl_state WHERE name LIKE 'changes.%'").GetAwaiter().GetResult();
        _store = new ChangeStore(_db);
    }

    private ChangeDetectionJob Job() => new(_store, _settings, _privacy, _events, new FakeTimeProvider(Now));

    private ChangeOptions Options() => ChangeOptions.From(_settings);

    private ChangeFeed Feed(params string[] allowed) => new(_store, _privacy, new Access(allowed), _settings, new FakeTimeProvider(Now));

    private Task Player(
        long uid,
        DateOnly day,
        long power,
        string name = "Aria",
        int tc = 25,
        long? aid = 500,
        string tag = "AAA",
        int kid = 240,
        int? rank = null,
        uint? loc = null,
        DateTime? recorded = null,
        DateTime? data = null
    ) =>
        _db.ExecuteAsync(
            "INSERT INTO player_snapshots (uid, day, governor_id, nick_name, kid, alliance_aid, alliance_tag, alliance_rank, power, kills, tc_level, loc_hash, data_utc, recorded_utc) "
                + "VALUES (@uid, @day, @gid, @name, @kid, @aid, @tag, @rank, @power, 1000000, @tc, @loc, @data, @recorded)",
            new
            {
                uid,
                day = day.ToDateTime(TimeOnly.MinValue),
                gid = uid + 1000,
                name,
                kid,
                aid,
                tag = aid is null ? null : tag,
                rank,
                power,
                tc,
                loc,
                data = data ?? Now.UtcDateTime,
                recorded = recorded ?? Now.UtcDateTime,
            }
        );

    private Task<long> Count(string where = "1=1") => _db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM change_events WHERE {where}");

    [Fact]
    public async Task Two_days_of_a_player_make_their_events_and_the_first_day_alone_makes_none()
    {
        await Player(1, D1, 100_000_000);
        Assert.Equal(0, await Job().DetectAsync(Now, Options(), CancellationToken.None));
        Assert.Equal(0, await Count());

        await Player(1, D2, 106_000_000, name: "Brenna", tc: 26, recorded: Now.UtcDateTime.AddMinutes(1));
        Assert.Equal(3, await Job().DetectAsync(Now.AddMinutes(2), Options(), CancellationToken.None));

        var power = await _db.QuerySingleOrDefaultAsync<(string Kind, int Severity, long Delta, decimal Pct)>(
            "SELECT kind, severity, delta, pct FROM change_events WHERE entity_kind = 'player' AND entity_id = 1 AND kind = 'power_up'"
        );
        Assert.Equal(("power_up", 1, 6_000_000L, 6.00m), power);
        Assert.Equal(
            1,
            await Count(
                "kind = 'rename' AND value_from = 'Aria' AND value_to = 'Brenna' AND day = '2026-12-07' AND prev_day = '2026-12-06' AND kid = 240"
            )
        );
        Assert.Equal(1, await Count("kind = 'tc_up' AND value_from = '25' AND value_to = '26'"));
        Assert.Equal(3, _events.Recorded.Count);
        Assert.All(_events.Recorded, e => Assert.Equal((ChangeKinds.Player, 1L, 0L), (e.EntityKind, e.EntityId, e.SubjectUid)));
    }

    [Fact]
    public async Task Detection_is_idempotent_and_a_corrected_snapshot_rewrites_the_event_in_place()
    {
        await Player(1, D1, 100_000_000);
        await Player(1, D2, 106_000_000);
        var job = Job();
        await job.DetectAsync(Now, Options(), CancellationToken.None);
        var id = await _db.ExecuteScalarAsync<long>("SELECT id FROM change_events WHERE kind = 'power_up'");

        // the same rows again: nothing new, nothing raised twice
        Assert.Equal(0, await job.DetectAsync(Now.AddMinutes(1), Options(), CancellationToken.None));
        Assert.Single(_events.Recorded);

        // the later row is corrected the same day: same event id, new payload
        // (the write time is set by hand: the test clock is fixed, the database's is not)
        await _db.ExecuteAsync(
            "UPDATE player_snapshots SET power = 110000000, recorded_utc = @at WHERE uid = 1 AND day = '2026-12-07'",
            new { at = Now.UtcDateTime.AddMinutes(1) }
        );
        Assert.Equal(0, await job.DetectAsync(Now.AddMinutes(2), Options(), CancellationToken.None));
        Assert.Equal(1, await Count("kind = 'power_up'"));
        Assert.Equal(
            (id, 10_000_000L),
            await _db.QuerySingleOrDefaultAsync<(long, long)>("SELECT id, delta FROM change_events WHERE kind = 'power_up'")
        );
        Assert.Single(_events.Recorded);
    }

    [Fact]
    public async Task A_correction_that_removes_a_change_removes_its_event_and_a_turned_around_one_replaces_it()
    {
        await Player(1, D1, 100_000_000);
        await Player(1, D2, 106_000_000);
        var job = Job();
        await job.DetectAsync(Now, Options(), CancellationToken.None);
        Assert.Equal(1, await Count("kind = 'power_up'"));

        // corrected to +4%: below the threshold, so the event is gone
        await _db.ExecuteAsync(
            "UPDATE player_snapshots SET power = 104000000, recorded_utc = @at WHERE uid = 1 AND day = '2026-12-07'",
            new { at = Now.UtcDateTime.AddMinutes(1) }
        );
        await job.DetectAsync(Now.AddMinutes(2), Options(), CancellationToken.None);
        Assert.Equal(0, await Count());

        // corrected to a fall: power_down, and no power_up left behind
        await _db.ExecuteAsync(
            "UPDATE player_snapshots SET power = 90000000, recorded_utc = @at WHERE uid = 1 AND day = '2026-12-07'",
            new { at = Now.UtcDateTime.AddMinutes(3) }
        );
        await job.DetectAsync(Now.AddMinutes(4), Options(), CancellationToken.None);
        Assert.Equal(1, await Count("kind = 'power_down'"));
        Assert.Equal(0, await Count("kind = 'power_up'"));
    }

    [Fact]
    public async Task An_earlier_day_that_arrives_late_makes_its_next_day_judged_against_it()
    {
        // day 2 is read first and has nothing to compare with
        await Player(1, D2, 120_000_000, recorded: Now.UtcDateTime.AddHours(-3));
        var job = Job();
        await job.DetectAsync(Now, Options(), CancellationToken.None);
        Assert.Equal(0, await Count());

        // day 1 arrives hours later; day 2's own write time did not move
        await Player(1, D1, 100_000_000, recorded: Now.UtcDateTime.AddHours(1));
        Assert.Equal(1, await job.DetectAsync(Now.AddHours(2), Options(), CancellationToken.None));
        Assert.Equal(1, await Count("entity_id = 1 AND kind = 'power_up' AND day = '2026-12-07' AND prev_day = '2026-12-06'"));
    }

    [Fact]
    public async Task A_copy_stored_late_with_older_data_is_still_caught_because_the_watermark_follows_the_write_time()
    {
        await Player(1, D1, 100_000_000, recorded: Now.UtcDateTime.AddHours(-3));
        await Player(1, D2, 100_000_000, recorded: Now.UtcDateTime.AddHours(-3));
        var job = Job();
        await job.DetectAsync(Now, Options(), CancellationToken.None);

        // another player whose data is a week old but which was written just now
        await Player(2, D1, 100_000_000, recorded: Now.UtcDateTime.AddMinutes(10), data: Now.UtcDateTime.AddDays(-7));
        await Player(2, D2, 130_000_000, recorded: Now.UtcDateTime.AddMinutes(10), data: Now.UtcDateTime.AddDays(-7));
        Assert.Equal(1, await job.DetectAsync(Now.AddMinutes(11), Options(), CancellationToken.None));
        var anomaly = await _db.ExecuteScalarAsync<int>("SELECT severity FROM change_events WHERE entity_id = 2 AND kind = 'power_up'");
        Assert.Equal(ChangeKinds.Anomaly, anomaly);
    }

    [Fact]
    public async Task A_run_stops_at_the_chunk_limit_and_the_next_run_carries_on()
    {
        _settings.Overrides["changes.batch_rows"] = 200;
        _settings.Overrides["changes.max_chunks_per_tick"] = 1;
        for (var uid = 1; uid <= 150; uid++)
        {
            await Player(uid, D1, 100_000_000, recorded: Now.UtcDateTime.AddSeconds(uid));
            await Player(uid, D2, 120_000_000, recorded: Now.UtcDateTime.AddSeconds(uid));
        }

        var job = Job();
        var first = await job.DetectAsync(Now.AddHours(1), Options(), CancellationToken.None);
        Assert.True(first is > 0 and < 150, $"one chunk of 200 rows covers about 100 players, not {first}");
        Assert.Null(await _store.CaughtUpAsync(CancellationToken.None));

        for (var i = 0; i < 5 && await Count() < 150; i++)
            await job.DetectAsync(Now.AddHours(2), Options(), CancellationToken.None);
        Assert.Equal(150, await Count("kind = 'power_up'"));
        Assert.NotNull(await _store.CaughtUpAsync(CancellationToken.None));
    }

    [Fact]
    public async Task An_opted_out_player_gets_no_events()
    {
        _privacy.Uids.Add("1");
        await Player(1, D1, 100_000_000);
        await Player(1, D2, 120_000_000);
        await Player(2, D1, 100_000_000);
        await Player(2, D2, 120_000_000);
        await Job().DetectAsync(Now, Options(), CancellationToken.None);
        Assert.Equal(0, await Count("entity_id = 1"));
        Assert.Equal(1, await Count("entity_id = 2"));
    }

    [Fact]
    public async Task Alliance_rosters_make_join_leave_and_rank_events_and_skip_opted_out_members()
    {
        _privacy.Uids.Add("4");
        foreach (var (uid, rank) in new[] { (1L, 3), (2L, 3), (3L, 4) })
            await Player(uid, D1, 100_000_000, rank: rank);
        foreach (var (uid, rank) in new[] { (2L, 4), (3L, 3), (4L, 1), (5L, 1) })
            await Player(uid, D2, 100_000_000, rank: rank);
        await Player(1, D2, 100_000_000, aid: 501, tag: "BBB", rank: 1);
        foreach (var (day, uids) in new[] { (D1, new[] { 1L, 2L, 3L }), (D2, new[] { 2L, 3L, 4L, 5L }) })
        {
            foreach (var uid in uids)
                await _db.ExecuteAsync(
                    "INSERT INTO alliance_roster_days (aid, day, uid) VALUES (500, @d, @uid)",
                    new { d = day.ToDateTime(TimeOnly.MinValue), uid }
                );
            await _db.ExecuteAsync(
                "INSERT INTO alliance_roster_complete (aid, day, data_utc) VALUES (500, @d, @now)",
                new { d = day.ToDateTime(TimeOnly.MinValue), now = Now.UtcDateTime }
            );
        }

        await Job().DetectAsync(Now, Options(), CancellationToken.None);

        var rows = await _db.QueryAsync<(string Kind, long Subject, string? From, string? To)>(
            "SELECT kind, subject_uid, value_from, value_to FROM change_events WHERE entity_kind = 'alliance' AND entity_id = 500 ORDER BY kind, subject_uid"
        );
        Assert.Equal(
            [
                ("member_demoted", 3L, "4", "3"),
                ("member_joined", 5L, null, null),
                ("member_left", 1L, null, "BBB"),
                ("member_promoted", 2L, "3", "4"),
            ],
            rows.ToArray()
        );
    }

    [Fact]
    public async Task Alliance_tag_changes_and_power_swings_are_events()
    {
        foreach (var (day, tag, power) in new[] { (D1, "AAA", 1_000_000_000L), (D2, "ZZZ", 1_050_000_000L) })
        {
            await _db.ExecuteAsync(
                "INSERT INTO alliance_snapshots (aid, day, kid, tag, name, power, member_count, data_utc) VALUES (500, @d, 240, @tag, 'Alpha', @power, 90, @now)",
                new
                {
                    d = day.ToDateTime(TimeOnly.MinValue),
                    tag,
                    power,
                    now = Now.UtcDateTime,
                }
            );
        }

        await Job().DetectAsync(Now, Options(), CancellationToken.None);
        Assert.Equal(1, await Count("entity_kind = 'alliance' AND kind = 'alliance_renamed' AND value_from = 'AAA' AND value_to = 'ZZZ'"));
        Assert.Equal(1, await Count("entity_kind = 'alliance' AND kind = 'power_swing' AND delta = 50000000 AND pct = 5.00"));
    }

    [Fact]
    public async Task A_disabled_job_does_nothing()
    {
        _settings.Overrides["changes.enabled"] = false;
        await Player(1, D1, 100_000_000);
        await Player(1, D2, 120_000_000);
        await Job().RunOnceAsync(Now, CancellationToken.None);
        Assert.Equal(0, await Count());
    }

    [Fact]
    public async Task The_feed_pages_newest_first_and_drops_what_the_visitor_may_not_see()
    {
        await Player(1, D1, 100_000_000, loc: 1);
        await Player(1, D2, 130_000_000, loc: 2, name: "Brenna");
        await Job().DetectAsync(Now, Options(), CancellationToken.None);

        var plain = await Feed().ForPlayerAsync(1, null, 10, CancellationToken.None);
        Assert.DoesNotContain(plain, e => e.Kind == ChangeKinds.MovedCity); // player.location not allowed
        Assert.Equal(ChangeKinds.Notable, plain.Single(e => e.Kind == ChangeKinds.PowerUp).Severity); // insights.anomalies not allowed: shown as a plain move

        var full = await Feed("player.location", "insights.anomalies").ForPlayerAsync(1, null, 10, CancellationToken.None);
        Assert.Contains(full, e => e.Kind == ChangeKinds.MovedCity);
        Assert.Equal(ChangeKinds.Anomaly, full.Single(e => e.Kind == ChangeKinds.PowerUp).Severity);
        Assert.True(full.Select(e => e.Id).SequenceEqual(full.Select(e => e.Id).OrderByDescending(i => i)));

        var older = await Feed("player.location").ForPlayerAsync(1, full[0].Id, 10, CancellationToken.None);
        Assert.DoesNotContain(older, e => e.Id >= full[0].Id);
        Assert.Single(await Feed("player.location").ForPlayerAsync(1, null, 1, CancellationToken.None));

        // A hidden moved_city row does not shrink a page: the feed reads on until the page is full.
        Assert.Equal(plain.Count, (await Feed().ForPlayerAsync(1, null, plain.Count, CancellationToken.None)).Count);
        Assert.Single(await Feed().ForPlayerAsync(1, null, 1, CancellationToken.None));
    }

    [Fact]
    public async Task The_feed_hides_an_opted_out_player_everywhere()
    {
        await Player(1, D1, 100_000_000);
        await Player(1, D2, 130_000_000);
        await Job().DetectAsync(Now, Options(), CancellationToken.None);
        var id = await _db.ExecuteScalarAsync<long>("SELECT id FROM change_events LIMIT 1");
        Assert.NotNull(await Feed().ByIdAsync(id, CancellationToken.None));

        _privacy.Uids.Add("1");
        Assert.Empty(await Feed().ForPlayerAsync(1, null, 10, CancellationToken.None));
        Assert.Empty(await Feed().MarkersAsync(ChangeKinds.Player, 1, D1, CancellationToken.None));
        Assert.Null(await Feed().ByIdAsync(id, CancellationToken.None));
    }

    [Fact]
    public async Task Several_events_are_read_by_id_in_one_go_and_the_hidden_or_missing_ones_are_left_out()
    {
        await Player(1, D1, 100_000_000);
        await Player(1, D2, 130_000_000);
        await Player(2, D1, 100_000_000, aid: 501, tag: "BBB");
        await Player(2, D2, 130_000_000, aid: 501, tag: "BBB");
        await Job().DetectAsync(Now, Options(), CancellationToken.None);
        var ids = (await _db.QueryAsync<long>("SELECT id FROM change_events WHERE entity_kind = 'player' ORDER BY id")).ToList();
        var one = await _db.ExecuteScalarAsync<long>("SELECT MIN(id) FROM change_events WHERE entity_kind = 'player' AND entity_id = 1");

        var found = await Feed().ByIdsAsync([.. ids, ids[0], 999_999], CancellationToken.None);
        Assert.Equal(ids.Count, found.Count);
        Assert.Equal((await Feed().ByIdAsync(one, CancellationToken.None))!.Kind, found[one].Kind);

        _privacy.Uids.Add("1");
        var visible = await Feed().ByIdsAsync(ids, CancellationToken.None);
        Assert.DoesNotContain(visible.Values, e => e.EntityId == 1);
        Assert.Contains(visible.Values, e => e.EntityId == 2);
        Assert.Empty(await Feed().ByIdsAsync([], CancellationToken.None));
    }

    [Fact]
    public async Task The_opt_out_handler_deletes_the_players_events_and_the_alliance_events_that_name_them()
    {
        await _db.ExecuteAsync(
            "INSERT INTO change_events (entity_kind, entity_id, subject_uid, kind, day, detected_utc) VALUES "
                + "('player', 1, 0, 'rename', '2026-12-07', @now), ('alliance', 500, 1, 'member_left', '2026-12-07', @now), ('alliance', 500, 2, 'member_left', '2026-12-07', @now)",
            new { now = Now.UtcDateTime }
        );
        await new IntelOptOutHandler(_store).HandleAsync(
            new PlayerOptedOut("1001", "1", RemovalSources.Owner, Now.UtcDateTime),
            CancellationToken.None
        );
        Assert.Equal(1, await Count());
        Assert.Equal(1, await Count("subject_uid = 2"));
    }

    [Fact]
    public async Task Pruning_deletes_old_events_in_batches()
    {
        for (var i = 0; i < 25; i++)
        {
            await _db.ExecuteAsync(
                "INSERT INTO change_events (entity_kind, entity_id, subject_uid, kind, day, detected_utc) VALUES ('player', @i, 0, 'rename', @day, @now)",
                new
                {
                    i,
                    day = i < 20 ? new DateTime(2025, 1, 1) : new DateTime(2026, 12, 1),
                    now = Now.UtcDateTime,
                }
            );
        }

        Assert.Equal(20, await _store.PruneAsync(new DateOnly(2026, 1, 1), 7, CancellationToken.None));
        Assert.Equal(5, await Count());
    }

    [Fact]
    public async Task The_admin_history_page_can_say_how_far_detection_has_read()
    {
        Assert.Null(await _store.CaughtUpAsync(CancellationToken.None));
        await Job().DetectAsync(Now, Options(), CancellationToken.None);
        Assert.Equal(Now.UtcDateTime, (await _store.CaughtUpAsync(CancellationToken.None))!.Value);
    }
}
