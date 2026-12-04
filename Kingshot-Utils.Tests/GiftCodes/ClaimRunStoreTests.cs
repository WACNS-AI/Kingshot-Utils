using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.GiftCodes;

public class ClaimRunStoreTests
{
    private const string Gid = "123456789";
    private static readonly IReadOnlyList<(long Id, string Code)> Codes = [(1, "AAA"), (2, "BBB")];

    private static async Task<long> UserAsync(RedeemEnv env, string key) =>
        (await UserSession.SignedInAsync(env.Site, SignInFlowTests.Id("Google", key, name: "Run " + key))).UserId!.Value;

    [Fact]
    public async Task A_second_active_run_for_one_user_is_refused()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var user = await UserAsync(env, "a");

        var first = await store.TryStartAsync(user, Gid, Codes, false, CancellationToken.None);

        Assert.NotNull(first);
        Assert.Null(await store.TryStartAsync(user, Gid, Codes, false, CancellationToken.None));
        var run = (await store.GetAsync(first.Value, CancellationToken.None))!;
        Assert.Equal(("queued", true, 2), (run.Status, run.Active, run.Codes.Count));
        Assert.Equal(["AAA", "BBB"], run.Codes.Select(c => c.Code));
    }

    [Fact]
    public async Task Racing_starts_for_one_user_let_exactly_one_through()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var user = await UserAsync(env, "race");

        var results = await Task.WhenAll(
            Enumerable.Range(0, 6).Select(_ => Task.Run(() => store.TryStartAsync(user, Gid, Codes, false, CancellationToken.None)))
        );

        Assert.Single(results, r => r is not null);
    }

    [Fact]
    public async Task Two_users_run_side_by_side()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();

        var a = await store.TryStartAsync(await UserAsync(env, "a"), Gid, Codes, false, CancellationToken.None);
        var b = await store.TryStartAsync(await UserAsync(env, "b"), Gid, Codes, false, CancellationToken.None);

        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.NotEqual(a, b);
    }

    [Fact]
    public async Task Finishing_frees_the_user_for_a_new_run()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var user = await UserAsync(env, "a");
        var first = (await store.TryStartAsync(user, Gid, Codes, false, CancellationToken.None))!.Value;
        await store.MarkRunningAsync(first, CancellationToken.None);
        await store.SetResultAsync(first, 0, "Success", CancellationToken.None);

        await store.FinishAsync(first, ClaimStop.Paused, CancellationToken.None);

        var done = (await store.GetAsync(first, CancellationToken.None))!;
        Assert.Equal(("done", false, ClaimStop.Paused), (done.Status, done.Active, done.Stop));
        Assert.NotNull(done.FinishedUtc);
        Assert.Equal(["Success", "Skipped"], done.Codes.Select(c => c.Result));
        var second = await store.TryStartAsync(user, Gid, Codes, false, CancellationToken.None);
        Assert.NotNull(second);
        Assert.Equal(second, (await store.LatestAsync(user, CancellationToken.None))!.Id);
    }

    [Fact]
    public async Task Totals_count_like_todays_result()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        IReadOnlyList<(long, string)> five = [(1, "A"), (2, "B"), (3, "C"), (4, "D"), (5, "E")];
        var id = (await store.TryStartAsync(await UserAsync(env, "a"), Gid, five, false, CancellationToken.None))!.Value;
        foreach (var (position, result) in new[] { (0, "Success"), (1, "AlreadyRedeemed"), (2, "Rejected"), (3, "Skipped") })
            await store.SetResultAsync(id, position, result, CancellationToken.None);

        var run = (await store.GetAsync(id, CancellationToken.None))!;

        Assert.Equal(new ClaimAllResult(1, 1, 1, ClaimStop.None), run.Totals);
    }

    [Fact]
    public async Task Capped_run_reports_cap_reached_only_when_nothing_else_stopped_it()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var capped = (await store.TryStartAsync(await UserAsync(env, "a"), Gid, Codes, true, CancellationToken.None))!.Value;
        var stopped = (await store.TryStartAsync(await UserAsync(env, "b"), Gid, Codes, true, CancellationToken.None))!.Value;
        await store.FinishAsync(capped, ClaimStop.None, CancellationToken.None);
        await store.FinishAsync(stopped, ClaimStop.Paused, CancellationToken.None);

        Assert.Equal(ClaimStop.CapReached, (await store.GetAsync(capped, CancellationToken.None))!.Totals.Stop);
        Assert.Equal(ClaimStop.Paused, (await store.GetAsync(stopped, CancellationToken.None))!.Totals.Stop);
    }

    [Fact]
    public async Task A_capped_run_that_is_interrupted_does_not_report_the_cap()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var run = (await store.TryStartAsync(await UserAsync(env, "a"), Gid, Codes, capped: true, CancellationToken.None))!.Value;

        env.Clock.Advance(ClaimRunStore.LeaseFor + TimeSpan.FromSeconds(1));
        await store.InterruptExpiredAsync(CancellationToken.None);

        var after = (await store.GetAsync(run, CancellationToken.None))!;
        Assert.Equal("interrupted", after.Status);
        Assert.Equal(ClaimStop.None, after.Totals.Stop);
    }

    [Fact]
    public async Task Recovery_leaves_a_run_with_a_current_lease_alone()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var user = await UserAsync(env, "a");
        var queued = (await store.TryStartAsync(user, Gid, Codes, false, CancellationToken.None))!.Value;

        env.Clock.Advance(ClaimRunStore.LeaseFor - TimeSpan.FromSeconds(1));

        Assert.Equal(0, await store.InterruptExpiredAsync(CancellationToken.None));
        Assert.True((await store.GetAsync(queued, CancellationToken.None))!.Active);
        Assert.Null(await store.TryStartAsync(user, Gid, Codes, false, CancellationToken.None)); // still the user's active run
    }

    [Fact]
    public async Task Recovery_interrupts_a_run_whose_lease_has_passed_and_frees_its_user()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var userA = await UserAsync(env, "a");
        var userB = await UserAsync(env, "b");
        var queued = (await store.TryStartAsync(userA, Gid, Codes, false, CancellationToken.None))!.Value;
        var running = (await store.TryStartAsync(userB, Gid, Codes, false, CancellationToken.None))!.Value;
        await store.MarkRunningAsync(running, CancellationToken.None);

        env.Clock.Advance(ClaimRunStore.LeaseFor + TimeSpan.FromSeconds(1));
        await store.InterruptExpiredAsync(CancellationToken.None); // the site's own worker may have done it first

        foreach (var id in new[] { queued, running })
        {
            var run = (await store.GetAsync(id, CancellationToken.None))!;
            Assert.Equal(("interrupted", false), (run.Status, run.Active));
            Assert.NotNull(run.FinishedUtc);
        }

        Assert.NotNull(await store.TryStartAsync(userA, Gid, Codes, false, CancellationToken.None));
        Assert.Equal(0, await store.InterruptExpiredAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Extending_a_lease_keeps_a_run_and_a_lost_run_says_so()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var run = (await store.TryStartAsync(await UserAsync(env, "a"), Gid, Codes, false, CancellationToken.None))!.Value;

        env.Clock.Advance(TimeSpan.FromSeconds(90));
        Assert.True(await store.ExtendLeaseAsync(run, CancellationToken.None));
        env.Clock.Advance(TimeSpan.FromSeconds(90)); // 180 s since the start, 90 s since the extension
        Assert.Equal(0, await store.InterruptExpiredAsync(CancellationToken.None));
        Assert.True((await store.GetAsync(run, CancellationToken.None))!.Active);

        env.Clock.Advance(TimeSpan.FromMinutes(5));
        await store.InterruptExpiredAsync(CancellationToken.None);
        Assert.False(await store.ExtendLeaseAsync(run, CancellationToken.None));
        Assert.False(await store.MarkRunningAsync(run, CancellationToken.None));
        Assert.False(await store.SetResultAsync(run, 0, "Success", CancellationToken.None));
        await store.FinishAsync(run, ClaimStop.None, CancellationToken.None);
        var after = (await store.GetAsync(run, CancellationToken.None))!;
        Assert.Equal("interrupted", after.Status);
        Assert.All(after.Codes, c => Assert.Null(c.Result)); // nothing was written to an interrupted run
    }

    [Fact]
    public async Task Prune_removes_only_finished_runs_older_than_the_limit()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        await env.Configure(s => s with { ClaimRunKeepDays = 90 }); // the site's own worker prunes by this when the clock moves on
        var old = (await store.TryStartAsync(await UserAsync(env, "a"), Gid, Codes, false, CancellationToken.None))!.Value;
        await store.FinishAsync(old, ClaimStop.None, CancellationToken.None);
        env.Clock.Advance(TimeSpan.FromDays(10));
        var recent = (await store.TryStartAsync(await UserAsync(env, "b"), Gid, Codes, false, CancellationToken.None))!.Value;
        await store.FinishAsync(recent, ClaimStop.None, CancellationToken.None);
        var active = (await store.TryStartAsync(await UserAsync(env, "c"), Gid, Codes, false, CancellationToken.None))!.Value;

        Assert.Equal(1, await store.PruneAsync(7, CancellationToken.None));

        Assert.Null(await store.GetAsync(old, CancellationToken.None));
        Assert.NotNull(await store.GetAsync(recent, CancellationToken.None));
        Assert.NotNull(await store.GetAsync(active, CancellationToken.None));
        Assert.Equal(0, await env.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM claim_run_codes WHERE run_id = @old", new { old }));
        Assert.Equal(0, await store.PruneAsync(7, CancellationToken.None));
    }

    [Fact]
    public async Task Deleting_the_user_removes_their_runs()
    {
        using var env = new RedeemEnv();
        var store = env.Get<ClaimRunStore>();
        var user = await UserAsync(env, "a");
        var id = (await store.TryStartAsync(user, Gid, Codes, false, CancellationToken.None))!.Value;

        await env.Db.ExecuteAsync("DELETE FROM users WHERE id = @user", new { user });

        Assert.Null(await store.GetAsync(id, CancellationToken.None));
        Assert.Equal(0, await env.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM claim_run_codes WHERE run_id = @id", new { id }));
    }
}
