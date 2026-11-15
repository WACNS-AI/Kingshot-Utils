using Kingshot_Utils.GiftCodes;
using Kingshot_Utils.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Privacy;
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
        Assert.True(await removals.AcceptAsync(await removals.RequestAsync(Gid, null, "please", null), null));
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
        Assert.True(await removals.AcceptAsync(await removals.RequestAsync("134423818", null, "please", null), null));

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
}
