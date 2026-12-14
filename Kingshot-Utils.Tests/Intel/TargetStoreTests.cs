using System.Net;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Intel.Targets;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>
/// My targets against MySQL (run in CI): the store's cap and duplicate rules, case-sensitive alliance keys, groups, the opt-out and privacy deletes,
/// the snapshot job's tracked list, and the page itself in English and Arabic. Each test has its own throwaway database.
/// </summary>
public sealed class TargetStoreTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static IMySqlDb Db(SiteFactory f) => f.Services.GetRequiredService<IMySqlDb>();

    private static Task<long> NewUserAsync(IMySqlDb db, string name) =>
        db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES (@name, REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { name }
        );

    private static TargetRef Ref(TargetKind kind, string key) => TargetKeys.Normalise(kind, key)!;

    [Fact]
    public async Task Insert_respects_the_cap_refuses_duplicates_and_keeps_alliance_tags_that_differ_only_by_case_apart()
    {
        using var f = NewFactory();
        var db = Db(f);
        var userId = await NewUserAsync(db, "Tracker");
        var store = new TargetStore(db, TimeProvider.System);

        Assert.NotNull(await store.InsertAsync(userId, Ref(TargetKind.Alliance, "240/ABC"), null, null, null, null, 2));
        Assert.NotNull(await store.InsertAsync(userId, Ref(TargetKind.Alliance, "240/abc"), null, null, null, null, 2));
        Assert.Null(await store.InsertAsync(userId, Ref(TargetKind.Kingdom, "240"), null, null, null, null, 2));
        Assert.Null(await store.InsertAsync(userId, Ref(TargetKind.Alliance, "240/ABC"), null, null, null, null, 10));

        Assert.Equal(2, await store.CountAsync(userId));
        Assert.Equal("abc", (await store.FindAsync(userId, TargetKind.Alliance, "240/abc"))!.Tag);
        Assert.Equal("ABC", (await store.FindAsync(userId, TargetKind.Alliance, "240/ABC"))!.Tag);
        Assert.Null(await store.FindAsync(userId, TargetKind.Alliance, "240/Abc"));
    }

    [Fact]
    public async Task Groups_are_per_user_limited_and_deleting_one_leaves_its_targets_ungrouped()
    {
        using var f = NewFactory();
        var db = Db(f);
        var userId = await NewUserAsync(db, "Grouper");
        var other = await NewUserAsync(db, "Other");
        var store = new TargetStore(db, TimeProvider.System);

        var rivals = await store.EnsureGroupAsync(userId, "Rivals", 2);
        Assert.NotNull(rivals);
        Assert.Equal(rivals, await store.EnsureGroupAsync(userId, "Rivals", 2));
        Assert.NotNull(await store.EnsureGroupAsync(userId, "Recruits", 2));
        Assert.Null(await store.EnsureGroupAsync(userId, "Third", 2));
        Assert.False(await store.GroupOwnedAsync(other, rivals!.Value));

        var id = (await store.InsertAsync(userId, Ref(TargetKind.Player, "12345"), null, null, rivals, "watch", 10))!.Value;
        Assert.Equal(1, (await store.GroupsAsync(userId)).Single(g => g.Id == rivals).Count);
        Assert.Equal(0, await store.DeleteGroupAsync(other, rivals.Value));
        Assert.Equal(1, await store.DeleteGroupAsync(userId, rivals.Value));
        var row = (await store.GetAsync(userId, id))!;
        Assert.Null(row.GroupId);
        Assert.Equal("watch", row.Note);
        Assert.Null(await store.GetAsync(other, id));
    }

    [Fact]
    public async Task An_opt_out_removes_every_users_target_on_the_player_and_the_privacy_store_clears_one_users_rows()
    {
        using var f = NewFactory();
        var db = Db(f);
        var a = await NewUserAsync(db, "A");
        var b = await NewUserAsync(db, "B");
        var store = new TargetStore(db, TimeProvider.System);
        await store.InsertAsync(a, Ref(TargetKind.Player, "77777"), null, null, null, null, 10);
        await store.InsertAsync(b, Ref(TargetKind.Player, "77777"), 9001, null, null, null, 10);
        await store.InsertAsync(b, Ref(TargetKind.Kingdom, "240"), null, null, null, null, 10);
        await store.EnsureGroupAsync(b, "Rivals", 5);

        Assert.Equal(2, await store.DeleteForPlayerAsync("77777", 9001));
        Assert.Equal(0, await store.CountAsync(a));
        Assert.Equal(1, await store.CountAsync(b));

        var privacy = new TargetsPrivacyStore(db);
        Assert.Equal(new TargetsPrivacyCounts(1, 1, 0), await privacy.CountAsync(b));
        await privacy.ClearAsync(b);
        Assert.Equal(new TargetsPrivacyCounts(0, 0, 0), await privacy.CountAsync(b));
    }

    [Fact]
    public async Task The_tracked_list_counts_watchers_and_finds_the_snapshot_of_a_target_added_before_its_uid_was_known()
    {
        using var f = NewFactory();
        var db = Db(f);
        var a = await NewUserAsync(db, "A");
        var b = await NewUserAsync(db, "B");
        var store = new TargetStore(db, TimeProvider.System);
        await store.InsertAsync(a, Ref(TargetKind.Player, "55555"), null, null, null, null, 10);
        await store.InsertAsync(b, Ref(TargetKind.Player, "55555"), null, null, null, null, 10);
        await store.InsertAsync(a, Ref(TargetKind.Player, "55556"), null, null, null, null, 10);
        await db.ExecuteAsync(
            "INSERT INTO player_snapshots (uid, day, governor_id, nick_name, power, data_utc) VALUES (4242, '2026-12-01', 55555, 'Snap', 1000, UTC_TIMESTAMP(6))"
        );

        var tracked = (await store.TrackedAsync(TargetKind.Player)).ToDictionary(e => e.Key);
        Assert.Equal(2, tracked["55555"].Watchers);
        Assert.Equal(4242, tracked["55555"].Uid);
        Assert.Equal(new DateOnly(2026, 12, 1), tracked["55555"].LastSnapshotDay);
        Assert.Null(tracked["55556"].LastSnapshotDay);

        var counts = await store.UserDistinctCountsAsync();
        Assert.Equal(2, counts.Players);
    }

    [Fact]
    public async Task A_made_up_id_that_never_gets_a_snapshot_is_refreshed_after_the_real_targets_once_the_grace_days_pass()
    {
        using var f = NewFactory();
        var db = Db(f);
        var a = await NewUserAsync(db, "A");
        var store = new TargetStore(db, TimeProvider.System);
        // One watcher each: without the grace rule the never-stored junk goes first and takes a slot; the real one has a stored snapshot.
        await store.InsertAsync(a, Ref(TargetKind.Player, "10000001"), null, null, null, null, 10);
        await store.InsertAsync(a, Ref(TargetKind.Player, "20000002"), null, null, null, null, 10);
        await store.InsertAsync(a, Ref(TargetKind.Player, "30000003"), null, null, null, null, 10);
        await db.ExecuteAsync("INSERT INTO player_snapshots (uid, day, governor_id, nick_name, power, data_utc) VALUES (77, '2026-12-13', 20000002, 'Real', 1000, UTC_TIMESTAMP(6))");
        await db.ExecuteAsync("UPDATE user_targets SET created_utc = UTC_TIMESTAMP(6) - INTERVAL 30 DAY WHERE governor_id = '10000001'");

        var tracked = await store.TrackedAsync(TargetKind.Player);
        Assert.All(tracked, e => Assert.NotNull(e.FirstTrackedUtc));
        var now = DateTime.UtcNow;
        Assert.Equal(["30000003", "20000002"], TargetSelection.Pick(tracked, 2, now, 7).Select(e => e.Key));
        Assert.Equal(["10000001", "30000003"], TargetSelection.Pick(tracked, 2, now, 0).Select(e => e.Key));
    }

    private sealed class FixedSite(SiteSettings s) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(s);

        public Task SaveAsync(SiteSettings next, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task The_coverage_set_includes_what_the_job_always_refreshes_even_when_it_falls_outside_the_caps()
    {
        using var f = NewFactory();
        var db = Db(f);
        var users = new List<long>();
        for (var i = 0; i < 2; i++)
            users.Add(await NewUserAsync(db, "U" + i));
        var store = new TargetStore(db, TimeProvider.System);
        // 25 kingdoms with two watchers fill the 20-kingdom cap; kingdom 999 has one watcher and would be left out by the user-target order.
        for (var k = 1; k <= 25; k++)
        {
            foreach (var u in users)
                await store.InsertAsync(u, Ref(TargetKind.Kingdom, k.ToString(System.Globalization.CultureInfo.InvariantCulture)), null, null, null, null, 100);
        }

        await store.InsertAsync(users[0], Ref(TargetKind.Kingdom, "999"), null, null, null, null, 100);
        await store.InsertAsync(users[0], Ref(TargetKind.Alliance, "999/HOME"), null, null, null, null, 100);
        await store.InsertAsync(users[0], Ref(TargetKind.Player, "40000004"), null, null, null, null, 100);
        var watchlist = f.Services.GetRequiredService<WatchlistStore>();
        await watchlist.AddPlayerAsync(50000005, null, null);
        await watchlist.AddAllianceAsync(240, "FEAT", null, null);
        await db.ExecuteAsync("INSERT INTO governor_links (user_id, governor_id, linked_utc) VALUES (@u, '60000006', UTC_TIMESTAMP(6))", new { u = users[1] });

        var coverage = new TargetCoverage(
            store,
            f.Services.GetRequiredService<ISettings>(),
            TimeProvider.System,
            new FixedSite(new SiteSettings { HomeKingdomId = 999, HomeAllianceTag = "HOME", SnapshotLinkedPlayers = true }),
            watchlist,
            f.Services.GetRequiredService<GovernorLinkStore>()
        );
        var covered = await coverage.RefreshedAsync(CancellationToken.None);

        Assert.Contains(TargetCoverage.Id(TargetKind.Kingdom, "999"), covered);
        Assert.Contains(TargetCoverage.Id(TargetKind.Alliance, "999/HOME"), covered);
        Assert.Contains(TargetCoverage.Id(TargetKind.Player, "50000005"), covered);
        Assert.Contains(TargetCoverage.Id(TargetKind.Alliance, "240/FEAT"), covered);
        Assert.Contains(TargetCoverage.Id(TargetKind.Player, "60000006"), covered);
        Assert.Contains(TargetCoverage.Id(TargetKind.Player, "40000004"), covered); // under its cap
        // The caps still apply to members' own targets: only 20 of the 25 kingdoms they track are covered, and nothing that is never read is.
        Assert.Equal(20, Enumerable.Range(1, 25).Count(k => covered.Contains(TargetCoverage.Id(TargetKind.Kingdom, k.ToString(System.Globalization.CultureInfo.InvariantCulture)))));
        Assert.DoesNotContain(TargetCoverage.Id(TargetKind.Player, "70000007"), covered);
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task The_page_lists_a_target_with_its_note_and_adds_another_from_a_posted_form(string culture)
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "targets-" + culture, name: "Targets " + culture));
        if (culture == "ar")
            s.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");
        var store = new TargetStore(Db(f), TimeProvider.System);
        await store.InsertAsync(s.UserId!.Value, Ref(TargetKind.Kingdom, "240"), null, null, null, "Strong in KvK", 50);

        var res = await s.GetAsync("/intel/targets");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await res.Content.ReadAsStringAsync();
        Assert.Contains("data-targets-list", html);
        Assert.Contains("data-target-note", html);
        Assert.Contains("Strong in KvK", html);
        Assert.Contains("href=\"/kingdoms/240\"", html);
        if (culture == "ar")
            Assert.Contains("dir=\"rtl\"", html);

        var added = await s.PostFormAsync(
            "/intel/targets",
            "/intel/targets/add",
            new()
            {
                ["kind"] = "player",
                ["key"] = "123456",
                ["returnUrl"] = "/intel/targets",
            }
        );
        Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
        Assert.Equal(2, await store.CountAsync(s.UserId!.Value));
    }
}
