using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RedeemRunTests
{
    private const string Gid = "123456789";
    private const string Gid2 = "223456789";

    private static async Task<RedeemEnv> WithPlayerAsync(string gid = Gid)
    {
        var env = new RedeemEnv();
        env.KnowPlayer(gid);
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(gid)).Result);
        return env;
    }

    // ------------------------------------------------------------------ registration --

    [Fact]
    public async Task Registration_validates_through_mightpulse_and_stores_the_kingdom()
    {
        using var env = await WithPlayerAsync();

        var p = (await env.Players.GetAsync(Gid))!;
        Assert.Equal((1241, "Hero", "NAM", "self"), (p.Kid!.Value, p.Nickname, p.AllianceTag, p.Source));
        Assert.Equal(RegisterResult.AlreadyRegistered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        Assert.Equal(RegisterResult.InvalidId, (await env.Players.RegisterSelfAsync("12ab")).Result);
    }

    [Fact]
    public async Task Unknown_player_is_not_registered()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Player.Returns(MightPulseStatus.NotFound);

        Assert.Equal(RegisterResult.NotFound, (await env.Players.RegisterSelfAsync(Gid)).Result);
        Assert.Null(await env.Players.GetAsync(Gid));
    }

    [Fact]
    public async Task MightPulse_down_registers_unverified_and_checks_before_redeeming()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Player.Returns(MightPulseStatus.Unavailable);

        var outcome = await env.Players.RegisterSelfAsync(Gid);
        Assert.Equal((RegisterResult.Registered, false), (outcome.Result, outcome.Verified));
        var code = await env.PublishAsync("VIP777");

        // Still down: the row is put off without asking the game.
        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Empty(env.Game.Calls);
        Assert.Equal("queued", await env.StatusAsync(code, Gid));

        // Back up: the kingdom is filled in and the code redeemed.
        env.KnowPlayer(Gid, kid: 777);
        env.Clock.Advance(TimeSpan.FromMinutes(11));
        await env.NewJob().RunBatchAsync(CancellationToken.None);
        Assert.Equal((Gid, 777, "VIP777"), Assert.Single(env.Game.Calls));
        Assert.Equal("success", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task Deferred_lookup_blocks_a_self_registered_outsider_until_eligible()
    {
        using var env = new RedeemEnv();
        await env.Configure(s => s with { HomeKingdomId = 1241, GiftRedeemWhoMayRegister = GiftRedeemAudience.HomeKingdom });
        env.MightPulse.Player.Returns(MightPulseStatus.Unavailable);
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        var code = await env.PublishAsync("VIP777");

        env.KnowPlayer(Gid, kid: 999);
        await env.NewJob().RunBatchAsync(CancellationToken.None);
        Assert.Empty(env.Game.Calls);
        Assert.Null((await env.Players.GetAsync(Gid))!.Kid);
        Assert.Equal("queued", await env.StatusAsync(code, Gid));

        env.KnowPlayer(Gid, kid: 1241);
        env.Clock.Advance(TimeSpan.FromMinutes(11));
        await env.NewJob().RunBatchAsync(CancellationToken.None);
        Assert.Equal((Gid, 1241, "VIP777"), Assert.Single(env.Game.Calls));
    }

    [Fact]
    public async Task Home_kingdom_setting_turns_away_outsiders()
    {
        using var env = new RedeemEnv();
        await env.Configure(s => s with { HomeKingdomId = 1241, GiftRedeemWhoMayRegister = GiftRedeemAudience.HomeKingdom });
        env.KnowPlayer(Gid, kid: 999);

        Assert.Equal(RegisterResult.NotAllowed, (await env.Players.RegisterSelfAsync(Gid)).Result);

        env.KnowPlayer(Gid, kid: 1241);
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
    }

    [Fact]
    public async Task Home_alliance_setting_accepts_extra_tags()
    {
        using var env = new RedeemEnv();
        await env.Configure(s =>
            s with
            {
                HomeKingdomId = 1241,
                HomeAllianceTag = "NAM",
                GiftRedeemAllianceTags = ["AC2"],
                GiftRedeemWhoMayRegister = GiftRedeemAudience.HomeAlliance,
            }
        );

        env.KnowPlayer(Gid, tag: "XYZ");
        Assert.Equal(RegisterResult.NotAllowed, (await env.Players.RegisterSelfAsync(Gid)).Result);
        env.KnowPlayer(Gid, tag: "ac2");
        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);
    }

    [Fact]
    public async Task Removed_player_may_register_but_no_name_is_stored()
    {
        using var env = new RedeemEnv();
        var removals = env.Get<PlayerRemovals>();
        Assert.True(await removals.AcceptAsync((await removals.RequestAsync(Gid, null, "please", null)).RequestId, null));
        env.KnowPlayer(Gid);

        Assert.Equal(RegisterResult.Registered, (await env.Players.RegisterSelfAsync(Gid)).Result);

        var p = (await env.Players.GetAsync(Gid))!;
        Assert.Null(p.Nickname);
        Assert.Null(p.AllianceTag);
        Assert.Equal(1241, p.Kid);
    }

    [Fact]
    public async Task Roster_registration_adds_members_and_skips_removed()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Alliance.Returns(Infrastructure.TestFixtures.Load<AllianceDto>("alliance_full.json"));
        var removals = env.Get<PlayerRemovals>();
        Assert.True(await removals.AcceptAsync((await removals.RequestAsync("134423818", null, "please", null)).RequestId, null));

        var first = await env.Players.RegisterRosterAsync(1241, "NAM", GiftCodePlayers.SourceOwner, CallPriority.Interactive);
        var again = await env.Players.RegisterRosterAsync(1241, "NAM", GiftCodePlayers.SourceSync, CallPriority.Background);

        Assert.True(first.Added > 5);
        Assert.Equal(1, first.SkippedRemoved);
        Assert.Equal((0, first.Added), (again.Added, again.Known));
        Assert.Null(await env.Players.GetAsync("134423818"));
        Assert.Equal("owner", (await env.Players.GetAsync("182042648"))!.Source);
    }

    // ------------------------------------------------------------------ the run --

    [Fact]
    public async Task Published_code_is_redeemed_for_every_registered_id()
    {
        using var env = await WithPlayerAsync();
        env.KnowPlayer(Gid2);
        await env.Players.RegisterSelfAsync(Gid2);

        var code = await env.PublishAsync("VIP777");
        Assert.Equal(2, await env.NewJob().RunBatchAsync(CancellationToken.None));

        Assert.Equal(2, env.Game.Calls.Count);
        Assert.Equal("success", await env.StatusAsync(code, Gid));
        Assert.Equal("success", await env.StatusAsync(code, Gid2));
        var progress = Assert.Single(await env.Queue.ProgressAsync());
        Assert.Equal((2L, 0L), (progress.Success, progress.Queued));
        Assert.Equal(0, await env.NewJob().RunBatchAsync(CancellationToken.None)); // nothing left
    }

    [Fact]
    public async Task Late_registration_gets_active_codes()
    {
        using var env = new RedeemEnv();
        var active = await env.PublishAsync("VIP777");
        var ended = await env.PublishAsync("OLD0001");
        await env.Codes.EndAsync(ended);
        env.KnowPlayer(Gid);

        await env.Players.RegisterSelfAsync(Gid);
        await env.NewJob().RunBatchAsync(CancellationToken.None);

        Assert.Equal("VIP777", Assert.Single(env.Game.Calls).Code);
        Assert.Equal("success", await env.StatusAsync(active, Gid));
        Assert.Null(await env.StatusAsync(ended, Gid));
    }

    [Fact]
    public async Task Rate_limited_answer_is_retried_later()
    {
        using var env = await WithPlayerAsync();
        env.KnowPlayer(Gid2);
        await env.Players.RegisterSelfAsync(Gid2);
        var code = await env.PublishAsync("VIP777");
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.RateLimited, "TOO FREQUENT"));

        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None)); // the batch stops at the "slow down"

        var state = await env.Queue.StateAsync();
        Assert.Equal(GiftRedeemService.PauseRateLimit, state.PauseReason);
        Assert.Equal(RedeemEnv.T0.UtcDateTime.AddMinutes(10), state.PausedUntilUtc);
        Assert.Equal(0, await env.NewJob().RunBatchAsync(CancellationToken.None)); // paused

        env.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(2, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Equal("success", await env.StatusAsync(code, Gid));
        Assert.Equal(0, await env.Db.ExecuteScalarAsync<int>("SELECT MIN(attempts) - 1 FROM gift_code_redemptions")); // the 429 was not counted
    }

    private static async Task UseProxiesAsync(RedeemEnv env, string proxies, bool direct = true)
    {
        var protector = env.Get<Kingshot_Utils.Secrets.ISecretProtector>();
        await env.Configure(s =>
            s with
            {
                GiftRedeemUseDirect = direct,
                GiftRedeemProxiesProtected = protector.Protect(Kingshot_Utils.Secrets.SecretPurposes.GiftRedeemProxies, proxies),
            }
        );
    }

    [Fact]
    public async Task Slow_down_rests_only_that_connection_and_the_row_moves_to_the_next()
    {
        using var env = await WithPlayerAsync();
        await UseProxiesAsync(env, "socks5://203.0.113.7:1080");
        var code = await env.PublishAsync("VIP777");
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.RateLimited, "TOO FREQUENT"));

        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.False((await env.Queue.StateAsync()).IsPaused(env.Clock.GetUtcNow().UtcDateTime));
        Assert.Equal("queued", await env.StatusAsync(code, Gid));

        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None)); // due again at once, over the proxy
        Assert.Equal(["direct", "socks5://203.0.113.7:1080"], env.Game.Exits);
        Assert.Equal("success", await env.StatusAsync(code, Gid));
        Assert.Equal(1, await env.Db.ExecuteScalarAsync<int>("SELECT attempts FROM gift_code_redemptions")); // the slow-down was not counted

        var exits = env.Get<IRedeemExits>().Status(await env.Get<ISiteSettingsService>().GetAsync());
        Assert.NotNull(exits.Single(e => !e.IsProxy).CoolingUntilUtc);
        Assert.Null(exits.Single(e => e.IsProxy).CoolingUntilUtc);
    }

    [Fact]
    public async Task Runs_pause_only_when_every_connection_is_resting_and_resume_clears_them()
    {
        using var env = await WithPlayerAsync();
        await UseProxiesAsync(env, "socks5://203.0.113.7:1080");
        var code = await env.PublishAsync("VIP777");
        env.Game.Default = new RedeemAnswer(RedeemOutcome.RateLimited, "TOO FREQUENT");

        await env.NewJob().RunBatchAsync(CancellationToken.None);
        await env.NewJob().RunBatchAsync(CancellationToken.None);

        var state = await env.Queue.StateAsync();
        Assert.Equal(GiftRedeemService.PauseRateLimit, state.PauseReason);
        Assert.Equal(RedeemEnv.T0.UtcDateTime.AddMinutes(10), state.PausedUntilUtc);
        Assert.Equal(0, await env.NewJob().RunBatchAsync(CancellationToken.None));

        env.Game.Default = new RedeemAnswer(RedeemOutcome.Success, "SUCCESS");
        await env.Queue.ResumeAsync();
        await env.Db.ExecuteAsync("UPDATE gift_code_redemptions SET next_attempt_utc = @t", new { t = RedeemEnv.T0.UtcDateTime });
        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Equal("success", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task A_failing_proxy_does_not_use_up_the_players_retries()
    {
        using var env = await WithPlayerAsync();
        await UseProxiesAsync(env, "socks5://203.0.113.7:1080", direct: false);
        var code = await env.PublishAsync("VIP777");
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.Failed, "Proxy error: refused", ExitProblem: true));

        await env.NewJob().RunBatchAsync(CancellationToken.None);

        Assert.Equal("queued", await env.StatusAsync(code, Gid));
        Assert.Equal(0, await env.Db.ExecuteScalarAsync<int>("SELECT attempts FROM gift_code_redemptions"));
        var state = await env.Queue.StateAsync();
        Assert.Equal(GiftRedeemService.PauseExits, state.PauseReason); // its only connection is resting
        env.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Equal("success", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task A_batch_holds_a_minute_of_calls_for_every_connection()
    {
        using var env = new RedeemEnv();
        // One call at a time, so the exits take turns in a fixed order. With parallel workers (3 here, one per exit) a
        // worker that frees its exit while another has not yet taken one can skip that exit's turn, so one exit may get
        // 3 of the 6 calls; in production the per-exit pacer then makes that call wait. Seen in CI on a busier runner.
        await env.Configure(s => s with { GiftRedeemPerMinute = 2, GiftRedeemParallelCalls = 1 });
        await UseProxiesAsync(env, "socks5://203.0.113.7:1080\nhttp://203.0.113.8:3128");
        foreach (var gid in new[] { "100000001", "100000002", "100000003", "100000004", "100000005", "100000006", "100000007" })
        {
            env.KnowPlayer(gid);
            await env.Players.RegisterSelfAsync(gid);
        }

        await env.PublishAsync("VIP777");
        Assert.Equal(6, await env.NewJob().RunBatchAsync(CancellationToken.None)); // 2 per minute x 3 connections
        Assert.Equal(2, env.Game.Exits.Count(e => e == "direct"));
    }

    [Fact]
    public async Task Non_json_answer_is_failed_and_retried()
    {
        using var env = await WithPlayerAsync();
        await env.Configure(s => s with { GiftRedeemMaxRetries = 2 });
        var code = await env.PublishAsync("VIP777");
        env.Game.Default = new RedeemAnswer(RedeemOutcome.Failed, "Unreadable answer (HTTP 200)");

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
            Assert.Equal(0, await env.NewJob().RunBatchAsync(CancellationToken.None)); // waits for the retry delay
            env.Clock.Advance(TimeSpan.FromMinutes(10));
        }

        Assert.Equal("failed", await env.StatusAsync(code, Gid)); // 1 try + 2 retries
        Assert.Equal(3, env.Game.Calls.Count);
        Assert.Equal(0, await env.NewJob().RunBatchAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Invalid_ids_pause_after_threshold()
    {
        using var env = await WithPlayerAsync();
        env.Game.Default = new RedeemAnswer(RedeemOutcome.InvalidId, "ROLE NOT EXIST");
        foreach (var c in new[] { "CODE0001", "CODE0002", "CODE0003", "CODE0004" })
            await env.PublishAsync(c);

        await env.NewJob().RunBatchAsync(CancellationToken.None);

        var p = (await env.Players.GetAsync(Gid))!;
        Assert.True(p.Paused);
        Assert.Equal(GiftRedeemService.PlayerPausedInvalid, p.PausedReason);
        Assert.Equal(3, env.Game.Calls.Count); // the fourth is not tried for a paused ID

        // Registering again resumes the ID.
        Assert.Equal(RegisterResult.AlreadyRegistered, (await env.Players.RegisterSelfAsync(Gid)).Result);
        Assert.False((await env.Players.GetAsync(Gid))!.Paused);
    }

    [Fact]
    public async Task Dead_code_is_ended_for_everyone()
    {
        using var env = await WithPlayerAsync();
        env.KnowPlayer(Gid2);
        await env.Players.RegisterSelfAsync(Gid2);
        var code = await env.PublishAsync("GONE0001");
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.CodeDead, "TIME ERROR (40007)"));

        await env.NewJob().RunBatchAsync(CancellationToken.None);

        Assert.Single(env.Game.Calls); // the second player's row is not tried
        Assert.Equal(GiftCodeStatus.Ended, (await env.Codes.GetAsync(code))!.Status);
        Assert.Equal("rejected", (await env.Queue.ResultsForAsync(env.Game.Calls[0].Fid)).Single().Status);
    }

    [Fact]
    public async Task Captcha_answer_needs_manual()
    {
        using var env = await WithPlayerAsync();
        env.KnowPlayer(Gid2);
        await env.Players.RegisterSelfAsync(Gid2);
        await env.PublishAsync("VIP777");
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.NeedsManual, "CAPTCHA CHECK ERROR"));

        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));

        var state = await env.Queue.StateAsync();
        Assert.Equal(GiftRedeemService.PauseCaptcha, state.PauseReason);
        Assert.Null(state.PausedUntilUtc);
        env.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(0, await env.NewJob().RunBatchAsync(CancellationToken.None)); // stays paused until the owner resumes
        Assert.Contains((await env.Queue.ResultsForAsync(env.Game.Calls[0].Fid)), r => r.Status == "manual");

        await env.Queue.ResumeAsync();
        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Run_resumes_after_restart()
    {
        using var env = await WithPlayerAsync();
        env.KnowPlayer(Gid2);
        await env.Players.RegisterSelfAsync(Gid2);
        var code = await env.PublishAsync("VIP777");
        await env.Configure(s => s with { GiftRedeemPerMinute = 1 }); // one row per batch

        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
        // A fresh job (as after a restart) picks up only what is left.
        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Equal(2, env.Game.Calls.Select(c => c.Fid).Distinct().Count());
        Assert.Equal("success", await env.StatusAsync(code, Gid));
        Assert.Equal("success", await env.StatusAsync(code, Gid2));
    }

    [Fact]
    public async Task Disabled_auto_redeem_does_nothing()
    {
        using var env = await WithPlayerAsync();
        await env.PublishAsync("VIP777");
        await env.Configure(s => s with { GiftRedeemEnabled = false });

        Assert.Equal(0, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Empty(env.Game.Calls);
    }

    [Fact]
    public async Task Redeem_now_handles_one_code_for_one_id()
    {
        using var env = await WithPlayerAsync();
        var code = await env.PublishAsync("VIP777");
        env.Game.Default = new RedeemAnswer(RedeemOutcome.AlreadyRedeemed, "RECEIVED");

        Assert.Equal((RedeemNowResult.Done, RedeemOutcome.AlreadyRedeemed), await env.Queue.RedeemNowAsync(Gid, code));
        Assert.Equal("already", await env.StatusAsync(code, Gid));
        Assert.Equal(RedeemNowResult.NotRegistered, (await env.Queue.RedeemNowAsync(Gid2, code)).Result);
        await env.Codes.EndAsync(code);
        Assert.Equal(RedeemNowResult.CodeNotActive, (await env.Queue.RedeemNowAsync(Gid, code)).Result);
    }

    [Fact]
    public async Task Redeem_now_saves_the_result_when_the_caller_gives_up_after_the_game_answered()
    {
        using var env = await WithPlayerAsync();
        var code = await env.PublishAsync("VIP777");
        using var gone = new CancellationTokenSource();
        env.Game.OnCall = () =>
        {
            gone.Cancel(); // the request's deadline fires while the game's answer is on its way back
            return Task.CompletedTask;
        };

        try
        {
            await env.Queue.RedeemNowAsync(Gid, code, gone.Token);
        }
        catch (OperationCanceledException)
        {
            // fine: only the stored result matters here
        }

        Assert.Equal("success", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task Redeem_now_does_not_send_a_second_request_for_an_in_flight_background_row()
    {
        using var env = new RedeemEnv();
        env.KnowPlayer(Gid);
        await env.Players.RegisterSelfAsync(Gid);
        var code = await env.PublishAsync("VIP777");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ =>
        {
            started.TrySetResult();
            return release.Task;
        };

        var background = env.NewJob().RunBatchAsync(CancellationToken.None);
        try
        {
            await started.Task.WaitAsync(Bound);
            var manual = await env.Queue.RedeemNowAsync(Gid, code).WaitAsync(Bound);
            Assert.Equal(RedeemNowResult.Postponed, manual.Result);
            Assert.Single(env.Game.Calls);
        }
        finally
        {
            release.TrySetResult();
            await background.WaitAsync(Bound);
        }

        Assert.Equal("success", await env.StatusAsync(code, Gid));
    }

    [Fact]
    public async Task Roster_sync_runs_when_due()
    {
        using var env = new RedeemEnv();
        env.MightPulse.Alliance.Returns(Infrastructure.TestFixtures.Load<AllianceDto>("alliance_full.json"));
        await env.Configure(s => s with { GiftRedeemSyncAlliances = ["1241/NAM"], GiftRedeemSyncHours = 24 });
        var sync = new GiftCodeRosterSync(env.Players, env.Queue, env.Get<ISiteSettingsService>(), env.Clock);

        Assert.True(await sync.SyncIfDueAsync(CancellationToken.None));
        Assert.False(await sync.SyncIfDueAsync(CancellationToken.None));
        env.Clock.Advance(TimeSpan.FromHours(25));
        Assert.True(await sync.SyncIfDueAsync(CancellationToken.None));
        Assert.Equal("sync", (await env.Players.GetAsync("182042648"))!.Source);
        Assert.Equal(CallPriority.Background, env.MightPulse.Alliance.Priorities[0]);
    }

    private static AllianceDto Nam(params string[] without)
    {
        var full = Infrastructure.TestFixtures.Load<AllianceDto>("alliance_full.json");
        return full with
        {
            Members = full.Members!.Where(m => !without.Contains(m.GovernorId?.ToString(System.Globalization.CultureInfo.InvariantCulture)))
                .ToList(),
        };
    }

    private static async Task<(RedeemEnv Env, GiftCodeRosterSync Sync)> SyncedNamAsync(GiftRedeemLeaverAction leavers)
    {
        var env = new RedeemEnv();
        env.MightPulse.Alliance.Returns(Nam());
        await env.Players.RegisterRosterAsync(1241, "NAM", GiftCodePlayers.SourceOwner, CallPriority.Interactive);
        await env.Configure(s => s with { GiftRedeemSyncAlliances = ["1241/NAM"], GiftRedeemSyncLeavers = leavers });
        return (env, new GiftCodeRosterSync(env.Players, env.Queue, env.Get<ISiteSettingsService>(), env.Clock));
    }

    [Fact]
    public async Task Sync_pauses_members_who_left_and_resumes_them_when_they_rejoin()
    {
        var (env, sync) = await SyncedNamAsync(GiftRedeemLeaverAction.Pause);
        using var _ = env;
        // Tagged NAM but registered by the player themselves: never touched.
        env.KnowPlayer(Gid, 1241, "NAM");
        await env.Players.RegisterSelfAsync(Gid);
        // Added by the owner from another alliance: not this sync's business.
        env.KnowPlayer(Gid2, 1241, "ABC");
        await env.Players.RegisterByOwnerAsync([Gid2]);

        env.MightPulse.Alliance.Returns(Nam(without: "182042648"));
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(new SyncTotals(0, 1), await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None));

        var left = (await env.Players.GetAsync("182042648"))!;
        Assert.True(left.Paused);
        Assert.Equal(GiftRedeemService.PlayerPausedLeft, left.PausedReason);
        Assert.False((await env.Players.GetAsync(Gid))!.Paused);
        Assert.False((await env.Players.GetAsync(Gid2))!.Paused);

        // A second sync while they are still gone changes nothing more.
        Assert.Equal(new SyncTotals(0, 0), await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None));

        var code = await env.PublishAsync("VIP777");
        env.MightPulse.Alliance.Returns(Nam());
        await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None);

        var back = (await env.Players.GetAsync("182042648"))!;
        Assert.False(back.Paused);
        Assert.Null(back.PausedReason);
        Assert.Equal("queued", await env.StatusAsync(code, "182042648"));
    }

    [Fact]
    public async Task Sync_keeps_an_owner_pause_and_refreshes_a_moved_members_alliance()
    {
        var (env, sync) = await SyncedNamAsync(GiftRedeemLeaverAction.Pause);
        using var _ = env;
        await env.Players.SetPausedAsync("182042648", true);
        await env.Db.ExecuteAsync(
            "UPDATE gift_code_players SET alliance_tag = 'OLD', nickname = 'Old name' WHERE governor_id = '134423818'"
        );

        env.MightPulse.Alliance.Returns(Nam(without: "182042648"));
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(0, (await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None)).Left);

        Assert.Equal(GiftRedeemService.PlayerPausedOwner, (await env.Players.GetAsync("182042648"))!.PausedReason);
        var moved = (await env.Players.GetAsync("134423818"))!;
        Assert.Equal("NAM", moved.AllianceTag);
        Assert.NotEqual("Old name", moved.Nickname);
    }

    [Fact]
    public async Task Sync_can_remove_leavers_or_keep_them()
    {
        var (env, sync) = await SyncedNamAsync(GiftRedeemLeaverAction.Remove);
        using var _ = env;
        var code = await env.PublishAsync("VIP777");
        await env.Queue.EnqueuePlayerAsync("182042648");
        env.MightPulse.Alliance.Returns(Nam(without: "182042648"));

        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(1, (await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None)).Left);
        Assert.Null(await env.Players.GetAsync("182042648"));
        Assert.Null(await env.StatusAsync(code, "182042648"));

        env.MightPulse.Alliance.Returns(Nam(without: "134423818"));
        await env.Configure(x => x with { GiftRedeemSyncLeavers = GiftRedeemLeaverAction.Keep });
        s = await env.Get<ISiteSettingsService>().GetAsync();
        var kept = await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None);
        Assert.Equal(1, kept.Added); // 182042648 is back on the roster, as a new sync registration
        Assert.Equal(0, kept.Left);
        Assert.False((await env.Players.GetAsync("134423818"))!.Paused);
    }

    [Fact]
    public async Task Remove_mode_keeps_an_owner_paused_registration_and_its_results()
    {
        const string moving = "182042648";
        var (env, sync) = await SyncedNamAsync(GiftRedeemLeaverAction.Remove);
        using var _ = env;
        var code = await env.PublishAsync("VIP777");
        await env.Queue.EnqueuePlayerAsync(moving);
        await env.Players.SetPausedAsync(moving, true);
        env.MightPulse.Alliance.Returns(Nam(moving));

        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(0, (await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None)).Left);
        Assert.Equal(GiftRedeemService.PlayerPausedOwner, (await env.Players.GetAsync(moving))!.PausedReason);
        Assert.NotNull(await env.StatusAsync(code, moving));
    }

    [Fact]
    public async Task Remove_mode_preserves_results_for_a_move_between_synced_alliances()
    {
        const string moving = "182042648";
        var (env, sync) = await SyncedNamAsync(GiftRedeemLeaverAction.Remove);
        using var _ = env;
        var code = await env.PublishAsync("VIP777");
        await env.Queue.EnqueuePlayerAsync(moving);
        var before = await env.StatusAsync(code, moving);
        Assert.NotNull(before);
        var destination = Nam() with { Tag = "NEW", Members = Nam().Members!.Where(m => m.GovernorId == 182042648).ToList() };
        env.MightPulse.Alliance
            .Enqueue(new MightPulseResult<AllianceDto>(MightPulseStatus.Ok, Nam(moving)))
            .Enqueue(new MightPulseResult<AllianceDto>(MightPulseStatus.Ok, destination));

        var s = (await env.Get<ISiteSettingsService>().GetAsync()) with { GiftRedeemSyncAlliances = ["1241/NAM", "1241/NEW"] };
        Assert.Equal(new SyncTotals(0, 0), await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None));
        Assert.Equal("NEW", (await env.Players.GetAsync(moving))!.AllianceTag);
        Assert.Equal(before, await env.StatusAsync(code, moving));
    }

    [Fact]
    public async Task Sync_ignores_an_empty_roster()
    {
        var (env, sync) = await SyncedNamAsync(GiftRedeemLeaverAction.Remove);
        using var _ = env;
        env.MightPulse.Alliance.Returns(Nam() with { Members = [] });

        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(new SyncTotals(0, 0), await sync.SyncNowAsync(s, CallPriority.Background, CancellationToken.None));
        Assert.NotNull(await env.Players.GetAsync("182042648"));
    }

    // ------------------------------------------------------------------ parallel batches --

    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private static async Task<List<string>> RegisterManyAsync(RedeemEnv env, int count)
    {
        var ids = new List<string>();
        for (var i = 1; i <= count; i++)
        {
            var gid = (300000000 + i).ToString(System.Globalization.CultureInfo.InvariantCulture);
            env.KnowPlayer(gid);
            await env.Players.RegisterSelfAsync(gid);
            ids.Add(gid);
        }

        return ids;
    }

    private static string Proxies(int n) => string.Join('\n', Enumerable.Range(0, n).Select(i => $"socks5://203.0.113.{10 + i}:1080"));

    private static async Task UntilAsync(Func<bool> condition)
    {
        using var cts = new CancellationTokenSource(Bound);
        while (!condition())
            await Task.Delay(10, cts.Token);
    }

    [Fact]
    public async Task Calls_run_in_parallel_up_to_the_setting()
    {
        using var env = new RedeemEnv();
        await UseProxiesAsync(env, Proxies(4), direct: false);
        await env.Configure(s => s with { GiftRedeemParallelCalls = 3 });
        await RegisterManyAsync(env, 6);
        await env.PublishAsync("VIP777");
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.Hold = _ => gate.Task;

        var run = env.NewJob().RunBatchAsync(CancellationToken.None);
        await UntilAsync(() => env.Game.Calls.Count == 3);
        await Task.Delay(150);
        Assert.Equal(3, env.Game.Calls.Count);

        gate.SetResult();
        Assert.Equal(6, await run.WaitAsync(Bound));
        Assert.Equal(3, env.Game.MaxConcurrent);
    }

    [Fact]
    public async Task One_connection_serialises_without_pausing()
    {
        using var env = new RedeemEnv();
        await env.Configure(s => s with { GiftRedeemParallelCalls = 16 });
        await RegisterManyAsync(env, 5);
        await env.PublishAsync("VIP777");

        Assert.Equal(5, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Equal(1, env.Game.MaxConcurrent);
        Assert.False((await env.Queue.StateAsync()).IsPaused(env.Clock.GetUtcNow().UtcDateTime));
    }

    [Fact]
    public async Task The_same_governor_is_never_in_flight_twice()
    {
        using var env = await WithPlayerAsync();
        await UseProxiesAsync(env, Proxies(4), direct: false);
        await env.Configure(s => s with { GiftRedeemParallelCalls = 8 });
        var one = await env.PublishAsync("VIP777");
        var two = await env.PublishAsync("VIP888");
        env.Game.Hold = _ => Task.Delay(50);

        Assert.Equal(2, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Equal(1, env.Game.MaxConcurrentPerGovernor);
        Assert.Equal("success", await env.StatusAsync(one, Gid));
        Assert.Equal("success", await env.StatusAsync(two, Gid));
    }

    [Fact]
    public async Task NeedsManual_stops_new_rows_but_lets_in_flight_finish()
    {
        using var env = new RedeemEnv();
        await UseProxiesAsync(env, Proxies(4), direct: false);
        await env.Configure(s => s with { GiftRedeemParallelCalls = 2 });
        await RegisterManyAsync(env, 6);
        var code = await env.PublishAsync("VIP777");
        var first = (await env.Queue.DueAsync(10))[0].GovernorId;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.AnswerFor = gid => gid == first ? new RedeemAnswer(RedeemOutcome.NeedsManual, "captcha") : null;
        var bothIn = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        env.Game.OnCall = () =>
        {
            lock (env.Game.Calls)
            {
                if (env.Game.Calls.Count == 2)
                    bothIn.TrySetResult();
            }
            return Task.CompletedTask;
        };
        env.Game.Hold = gid => gid == first ? bothIn.Task : gate.Task;

        var run = env.NewJob().RunBatchAsync(CancellationToken.None);
        await UntilAsync(() => env.Game.Calls.Count == 2);
        await UntilAsync(() => env.Queue.StateAsync().GetAwaiter().GetResult().PauseReason == GiftRedeemService.PauseCaptcha);
        gate.SetResult();

        var handled = await run.WaitAsync(Bound);
        Assert.Equal(env.Game.Calls.Count, handled);
        Assert.Equal(2, handled);
        Assert.Equal("manual", await env.StatusAsync(code, first));
        var other = env.Game.Calls.Single(c => c.Fid != first).Fid;
        Assert.Equal("success", await env.StatusAsync(code, other));
        Assert.Equal(GiftRedeemService.PauseCaptcha, (await env.Queue.StateAsync()).PauseReason);
    }

    [Fact]
    public async Task A_timed_pause_never_replaces_an_open_ended_one()
    {
        using var env = new RedeemEnv();
        await env.Queue.PauseAsync(GiftRedeemService.PauseCaptcha, null);

        await env.Queue.PauseAsync(GiftRedeemService.PauseExits, env.Clock.GetUtcNow().UtcDateTime.AddMinutes(10));

        var state = await env.Queue.StateAsync();
        Assert.Equal(GiftRedeemService.PauseCaptcha, state.PauseReason);
        Assert.Null(state.PausedUntilUtc);
        await env.Queue.PauseAsync(GiftRedeemService.PauseOwner, null); // open-ended pauses still apply
        Assert.Equal(GiftRedeemService.PauseOwner, (await env.Queue.StateAsync()).PauseReason);
    }

    [Fact]
    public async Task Paused_queue_after_a_rate_limit_starts_no_new_rows()
    {
        using var env = new RedeemEnv();
        await RegisterManyAsync(env, 3);
        await env.PublishAsync("VIP777");
        env.Game.Script.Enqueue(new RedeemAnswer(RedeemOutcome.RateLimited, "TOO FREQUENT"));

        Assert.Equal(1, await env.NewJob().RunBatchAsync(CancellationToken.None));
        Assert.Single(env.Game.Calls);
    }
}
