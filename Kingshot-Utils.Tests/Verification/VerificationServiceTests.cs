using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.Verification;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Verification;

/// <summary>The rename path of faster verification against a real database and a fake game-data reader: start, check, claim paths, review, sweep.</summary>
public sealed class VerificationServiceTests : IDisposable
{
    private const string G1 = "920000001";
    private const string G2 = "920000002";

    private readonly SiteFactory _f = new();
    private readonly FakeRefresher _game = new();

    public void Dispose() => _f.Dispose();

    private sealed class FakeRefresher : IMightPulseRefresher
    {
        public MightPulseResult<object> Next { get; set; } = new(MightPulseStatus.Unavailable);
        public int Calls => _calls;
        private int _calls;
        public string? SourceSeen { get; private set; }

        public Task<MightPulseResult<object>> RefreshAsync(MightPulseResource r, CallPriority p, long? userId, CancellationToken ct)
        {
            Interlocked.Increment(ref _calls);
            SourceSeen = ApiCallSource.Now;
            return Task.FromResult(Next);
        }

        public Task<MightPulseResult<object>> FetchMissAsync(MightPulseResource r, CancellationToken ct) => throw new NotSupportedException();

        public void Answer(string governorId, string name, bool fresh = true, DateTime? cachedAtUtc = null) =>
            Next = new MightPulseResult<object>(
                MightPulseStatus.Ok,
                new PlayerDto
                {
                    GovernorId = long.Parse(governorId),
                    Fresh = fresh,
                    CachedAt = cachedAtUtc is { } at ? (at - DateTime.UnixEpoch).TotalSeconds : null,
                    Player = new PlayerBaseDto { NickName = name, GovernorId = long.Parse(governorId) },
                }
            );
    }

    private IServiceProvider Sp => _f.Services;
    private IMySqlDb Db => Sp.GetRequiredService<IMySqlDb>();

    private VerificationService Service() =>
        new(
            Sp.GetRequiredService<VerificationAttemptStore>(),
            Sp.GetRequiredService<GovernorLinkStore>(),
            Sp.GetRequiredService<GovernorClaimStore>(),
            Sp.GetRequiredService<GovernorVerification>(),
            _game,
            Sp.GetRequiredService<IPlayerPrivacy>(),
            Sp.GetRequiredService<ISettings>(),
            Sp.GetRequiredService<ISiteSettingsService>(),
            Db,
            Sp.GetRequiredService<IDomainEventPublisher>(),
            TimeProvider.System
        );

    private async Task<long> UserAsync(string name)
    {
        _ = Db;
        return await Db.ExecuteScalarAsync<long>(
            "INSERT INTO users (display_name, security_stamp, created_utc) VALUES (@name, REPEAT('a', 32), UTC_TIMESTAMP(6)); SELECT LAST_INSERT_ID();",
            new { name = "VS " + name }
        );
    }

    private async Task<long> LinkedUserAsync(string name, string governorId)
    {
        var id = await UserAsync(name);
        Assert.Equal(GovernorLinkResult.Linked, await Sp.GetRequiredService<GovernorLinkStore>().LinkAsync(id, governorId));
        return id;
    }

    private Task SetAsync(string key, string json) => Sp.GetRequiredService<ISettings>().SetAsync(key, json, "test");

    private Task<string?> StatusAsync(long attemptId) => Db.ExecuteScalarAsync<string?>("SELECT status FROM verification_attempts WHERE id = @attemptId", new { attemptId });

    [Fact]
    public async Task Start_is_idempotent_and_gives_a_code_of_the_set_length()
    {
        var user = await LinkedUserAsync("start", G1);
        await SetAsync("verify.rename.code_length", "6");
        var first = await Service().StartRenameAsync(user);
        var second = await Service().StartRenameAsync(user);
        Assert.Equal(StartState.Started, first.State);
        Assert.Equal(StartState.Existing, second.State);
        Assert.Equal(first.Attempt!.Id, second.Attempt!.Id);
        Assert.Equal(6, first.Attempt.Code.Length);
        Assert.Equal(G1, first.Attempt.GovernorId);
        Assert.True(first.Attempt.ExpiresUtc > DateTime.UtcNow.AddMinutes(25));
    }

    [Fact]
    public async Task Start_needs_a_link_and_refuses_when_verified_or_switched_off()
    {
        var none = await UserAsync("nolink");
        Assert.Equal(StartState.NotLinked, (await Service().StartRenameAsync(none)).State);

        var user = await LinkedUserAsync("already", G1);
        await Sp.GetRequiredService<IGovernorVerification>().GrantAsync(user, G1, VerificationMethods.Owner);
        Assert.Equal(StartState.AlreadyVerified, (await Service().StartRenameAsync(user)).State);

        var other = await LinkedUserAsync("off", G2);
        await SetAsync("verify.rename.enabled", "false");
        Assert.Equal(StartState.RenameOff, (await Service().StartRenameAsync(other)).State);
        await SetAsync("verify.enabled", "false");
        Assert.Equal(StartState.Disabled, (await Service().StartRenameAsync(other)).State);
    }

    [Fact]
    public async Task A_new_code_after_the_daily_limit_is_refused()
    {
        var user = await LinkedUserAsync("cap", G1);
        await SetAsync("verify.attempts_per_day", "2");
        var service = Service();
        for (var i = 0; i < 2; i++)
        {
            var started = await service.StartRenameAsync(user);
            Assert.Equal(StartState.Started, started.State);
            await service.CancelAsync(user, started.Attempt!.Id);
        }

        var third = await service.StartRenameAsync(user);
        Assert.Equal(StartState.RateLimited, third.State);
        Assert.InRange(third.RetryMinutes!.Value, 1, 24 * 60);
    }

    [Fact]
    public async Task A_name_with_the_code_verifies_by_rename_code_and_the_read_is_tagged_verify()
    {
        var user = await LinkedUserAsync("pass", G1);
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        _game.Answer(G1, "Raven " + attempt.Code.ToLowerInvariant());

        var outcome = await Service().CheckRenameAsync(user, attempt.Id);

        Assert.Equal(CheckState.Passed, outcome.State);
        Assert.Equal("verify", _game.SourceSeen);
        var info = await Sp.GetRequiredService<IGovernorVerification>().GetAsync(user);
        Assert.Equal(VerificationMethods.RenameCode, info!.Method);
        Assert.Equal(AttemptStatuses.Passed, await StatusAsync(attempt.Id));
        // Spent: a second check finds nothing open.
        Assert.Equal(CheckState.NotOpen, (await Service().CheckRenameAsync(user, attempt.Id)).State);
    }

    [Fact]
    public async Task A_name_without_the_code_grants_nothing_and_shows_the_name_read()
    {
        var user = await LinkedUserAsync("missing", G1);
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        _game.Answer(G1, "Raven");

        var outcome = await Service().CheckRenameAsync(user, attempt.Id);

        Assert.Equal(CheckState.NameMissing, outcome.State);
        Assert.Equal("Raven", outcome.SeenName);
        Assert.Equal(1, outcome.Attempt!.Checks);
        Assert.Null(await Sp.GetRequiredService<IGovernorVerification>().GetAsync(user));
        Assert.Equal(AttemptStatuses.Open, await StatusAsync(attempt.Id));
    }

    [Fact]
    public async Task Old_data_not_found_and_a_down_service_each_get_their_own_state_and_never_grant()
    {
        var user = await LinkedUserAsync("states", G1);
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;

        _game.Answer(G1, "Raven", fresh: false, cachedAtUtc: DateTime.UtcNow.AddHours(-1));
        Assert.Equal(CheckState.NotFresh, (await Service().CheckRenameAsync(user, attempt.Id)).State);

        _game.Next = new MightPulseResult<object>(MightPulseStatus.NotFound);
        Assert.Equal(CheckState.NotFound, (await Service().CheckRenameAsync(user, attempt.Id)).State);

        _game.Next = new MightPulseResult<object>(MightPulseStatus.Unavailable);
        var down = await Service().CheckRenameAsync(user, attempt.Id);
        Assert.Equal(CheckState.ApiDown, down.State);
        Assert.Equal(attempt.ExpiresUtc, down.Attempt!.ExpiresUtc); // the code stays valid
        Assert.Null(await Sp.GetRequiredService<IGovernorVerification>().GetAsync(user));
    }

    [Fact]
    public async Task An_answer_about_another_player_does_not_pass()
    {
        var user = await LinkedUserAsync("other", G1);
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        _game.Answer(G2, "Raven " + attempt.Code);
        Assert.Equal(CheckState.NotFound, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        Assert.Null(await Sp.GetRequiredService<IGovernorVerification>().GetAsync(user));
    }

    [Fact]
    public async Task A_code_is_used_up_after_max_checks_and_the_game_is_not_asked_again()
    {
        var user = await LinkedUserAsync("usedup", G1);
        await SetAsync("verify.rename.max_checks", "2");
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        _game.Answer(G1, "Raven");
        Assert.Equal(CheckState.NameMissing, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        Assert.Equal(CheckState.NameMissing, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        var calls = _game.Calls;
        Assert.Equal(CheckState.UsedUp, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        Assert.Equal(calls, _game.Calls);
    }

    [Fact]
    public async Task Concurrent_checks_never_exceed_the_limit_and_the_game_is_asked_at_most_that_often()
    {
        var user = await LinkedUserAsync("race", G1);
        await SetAsync("verify.rename.max_checks", "3");
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        _game.Answer(G1, "Raven");

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Service().CheckRenameAsync(user, attempt.Id)));

        Assert.Equal(3, outcomes.Count(o => o.State == CheckState.NameMissing));
        Assert.Equal(7, outcomes.Count(o => o.State == CheckState.UsedUp));
        Assert.Equal(3, _game.Calls);
        Assert.Equal(3, await Db.ExecuteScalarAsync<int>("SELECT checks FROM verification_attempts WHERE id = @id", new { id = attempt.Id }));
    }

    [Fact]
    public async Task An_expired_code_is_marked_expired_and_a_stranger_cannot_check_it()
    {
        var user = await LinkedUserAsync("expired", G1);
        var stranger = await UserAsync("stranger");
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        Assert.Equal(CheckState.NotOpen, (await Service().CheckRenameAsync(stranger, attempt.Id)).State);

        await Db.ExecuteAsync("UPDATE verification_attempts SET expires_utc = @past WHERE id = @id", new { past = DateTime.UtcNow.AddMinutes(-1), id = attempt.Id });
        Assert.Equal(CheckState.Expired, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        Assert.Equal(AttemptStatuses.Expired, await StatusAsync(attempt.Id));
    }

    [Fact]
    public async Task Checks_per_hour_are_limited_across_codes()
    {
        var user = await LinkedUserAsync("hourly", G1);
        await SetAsync("verify.rename.checks_per_hour", "1");
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        _game.Answer(G1, "Raven");
        Assert.Equal(CheckState.NameMissing, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        var limited = await Service().CheckRenameAsync(user, attempt.Id);
        Assert.Equal(CheckState.RateLimited, limited.State);
        Assert.NotNull(limited.RetryMinutes);
    }

    [Fact]
    public async Task Concurrent_starts_make_one_code_and_never_pass_the_daily_cap()
    {
        var user = await LinkedUserAsync("startrace", G1);
        await SetAsync("verify.attempts_per_day", "1");

        var results = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Service().StartRenameAsync(user)));

        // One attempt row; every request got that same code (Started once, Existing for the rest).
        Assert.Equal(1, await Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM verification_attempts WHERE user_id = @user", new { user }));
        Assert.Equal(1, results.Count(r => r.State == StartState.Started));
        Assert.All(results, r => Assert.Contains(r.State, new[] { StartState.Started, StartState.Existing }));
        Assert.Single(results.Select(r => r.Attempt!.Id).Distinct());
    }

    [Fact]
    public async Task The_hourly_check_limit_counts_only_the_checks_inside_the_hour()
    {
        var user = await LinkedUserAsync("window", G1);
        await SetAsync("verify.rename.checks_per_hour", "3");
        await SetAsync("verify.rename.max_checks", "10");
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        _game.Answer(G1, "Raven");
        Assert.Equal(CheckState.NameMissing, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        Assert.Equal(CheckState.NameMissing, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        // Those two checks were 70 minutes ago; one more now. Three checks on the attempt, one inside the hour.
        await Db.ExecuteAsync("UPDATE verification_checks SET checked_utc = DATE_SUB(checked_utc, INTERVAL 70 MINUTE) WHERE attempt_id = @id", new { id = attempt.Id });
        Assert.Equal(CheckState.NameMissing, (await Service().CheckRenameAsync(user, attempt.Id)).State);

        // The attempt's lifetime total (3) would reach the limit; the window holds 1, so this check is allowed, and the next one too.
        Assert.Equal(CheckState.NameMissing, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        Assert.Equal(CheckState.NameMissing, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        Assert.Equal(CheckState.RateLimited, (await Service().CheckRenameAsync(user, attempt.Id)).State);
    }

    [Fact]
    public async Task Unlinking_ends_the_attempt()
    {
        var user = await LinkedUserAsync("unlink", G1);
        var attempt = (await Service().StartRenameAsync(user)).Attempt!;
        await Sp.GetRequiredService<GovernorLinkStore>().UnlinkAsync(user);
        _game.Answer(G1, "Raven " + attempt.Code);
        Assert.Equal(CheckState.NotOpen, (await Service().CheckRenameAsync(user, attempt.Id)).State);
        Assert.Equal(AttemptStatuses.Cancelled, await StatusAsync(attempt.Id));
    }

    // ---- claims ---------------------------------------------------------------------------------------------------------

    private async Task<(long Holder, long Claimant, VerificationAttempt Attempt, long ClaimId)> ClaimAsync(string key)
    {
        var holder = await LinkedUserAsync(key + "-holder", G1);
        var claimant = await UserAsync(key + "-claimant");
        var started = await Service().StartRenameForClaimAsync(claimant, G1);
        Assert.Equal(StartState.Started, started.State);
        Assert.NotNull(started.Attempt!.ClaimId);
        return (holder, claimant, started.Attempt, started.Attempt.ClaimId!.Value);
    }

    [Fact]
    public async Task A_claim_by_rename_files_a_claim_without_a_screenshot_and_a_normal_six_character_code()
    {
        var (_, claimant, attempt, claimId) = await ClaimAsync("file");
        var claim = (await Sp.GetRequiredService<GovernorClaimStore>().GetAsync(claimId))!;
        Assert.Equal("rename-code", claim.Method);
        Assert.False(claim.HasScreenshot);
        Assert.Equal(GovernorClaimStore.CodeLength, claim.Code.Length);
        Assert.Equal(attempt.Id, claim.AttemptId);
        Assert.Equal(claimant, claim.ClaimantUserId);
        // The same press again returns the same attempt.
        Assert.Equal(attempt.Id, (await Service().StartRenameForClaimAsync(claimant, G1)).Attempt!.Id);
    }

    [Fact]
    public async Task A_claim_start_on_a_free_or_own_id_says_so()
    {
        var user = await LinkedUserAsync("own", G1);
        Assert.Equal(StartState.NotHeld, (await Service().StartRenameForClaimAsync(user, G1)).State);
        Assert.Equal(StartState.NotHeld, (await Service().StartRenameForClaimAsync(user, G2)).State);
    }

    [Fact]
    public async Task A_passed_rename_moves_an_id_held_by_an_unverified_account_at_once()
    {
        var (holder, claimant, attempt, claimId) = await ClaimAsync("auto");
        _game.Answer(G1, "Raven " + attempt.Code);

        Assert.Equal(CheckState.Passed, (await Service().CheckRenameAsync(claimant, attempt.Id)).State);

        Assert.Equal(claimant, await Sp.GetRequiredService<GovernorLinkStore>().HolderOfAsync(G1));
        Assert.Equal(VerificationMethods.RenameCode, (await Sp.GetRequiredService<IGovernorVerification>().GetAsync(claimant))!.Method);
        var claim = (await Sp.GetRequiredService<GovernorClaimStore>().GetAsync(claimId))!;
        Assert.Equal(GovernorClaimStatus.Approved, claim.Status);
        Assert.Equal("rename-code approved", claim.AutoResult);
        Assert.Null(await Sp.GetRequiredService<IGovernorVerification>().GetAsync(holder));
    }

    [Fact]
    public async Task A_passed_rename_on_an_id_held_by_a_screenshot_verified_account_still_moves_it()
    {
        var (holder, claimant, attempt, _) = await ClaimAsync("shot");
        await SetAsync("verify.rename.claim_over_verified", "\"refuse\""); // would refuse a strong holder; a screenshot holder is not strong
        await Sp.GetRequiredService<IGovernorVerification>().GrantAsync(holder, G1, VerificationMethods.Screenshot);
        _game.Answer(G1, "Raven " + attempt.Code);

        Assert.Equal(CheckState.Passed, (await Service().CheckRenameAsync(claimant, attempt.Id)).State);
        Assert.Equal(claimant, await Sp.GetRequiredService<GovernorLinkStore>().HolderOfAsync(G1));
    }

    [Theory]
    [InlineData("queue", CheckState.PassedForOwner, GovernorClaimStatus.Open, "rename-code passed")]
    [InlineData("refuse", CheckState.Refused, GovernorClaimStatus.Rejected, "rename-code refused")]
    [InlineData("auto", CheckState.Passed, GovernorClaimStatus.Approved, "rename-code approved")]
    public async Task A_passed_rename_on_an_id_a_strongly_verified_account_holds_follows_the_setting(string mode, CheckState state, GovernorClaimStatus claimStatus, string autoResult)
    {
        var (holder, claimant, attempt, claimId) = await ClaimAsync("strong-" + mode);
        await Sp.GetRequiredService<IGovernorVerification>().GrantAsync(holder, G1, VerificationMethods.RenameCode);
        await SetAsync("verify.rename.claim_over_verified", "\"" + mode + "\"");
        _game.Answer(G1, "Raven " + attempt.Code);

        Assert.Equal(state, (await Service().CheckRenameAsync(claimant, attempt.Id)).State);

        var claim = (await Sp.GetRequiredService<GovernorClaimStore>().GetAsync(claimId))!;
        Assert.Equal(claimStatus, claim.Status);
        Assert.Equal(autoResult, claim.AutoResult);
        var movedTo = mode == "auto" ? claimant : holder;
        Assert.Equal(movedTo, await Sp.GetRequiredService<GovernorLinkStore>().HolderOfAsync(G1));
    }

    [Fact]
    public async Task With_auto_approve_off_a_passed_rename_waits_for_the_owner()
    {
        var (_, claimant, attempt, claimId) = await ClaimAsync("manual");
        await SetAsync("verify.rename.auto_approve_claims", "false");
        _game.Answer(G1, "Raven " + attempt.Code);
        Assert.Equal(CheckState.PassedForOwner, (await Service().CheckRenameAsync(claimant, attempt.Id)).State);
        Assert.Equal(GovernorClaimStatus.Open, (await Sp.GetRequiredService<GovernorClaimStore>().GetAsync(claimId))!.Status);
    }

    // ---- review and sweep ------------------------------------------------------------------------------------------------

    private async Task<long> ReviewAttemptAsync(long user, string governorId, string method, long? claimId = null)
    {
        var id = await Sp.GetRequiredService<VerificationAttemptStore>().InsertAsync(user, governorId, method, "TESTCODE", claimId, DateTime.UtcNow, DateTime.UtcNow.AddHours(1));
        await Db.ExecuteAsync("UPDATE verification_attempts SET status = 'review' WHERE id = @id", new { id });
        await Db.ExecuteAsync(
            "INSERT INTO verification_images (attempt_id, ord, content_type, bytes, created_utc, delete_after_utc) VALUES (@id, 0, 'image/png', @bytes, UTC_TIMESTAMP(6), DATE_ADD(UTC_TIMESTAMP(6), INTERVAL 1 DAY))",
            new { id, bytes = new byte[] { 1, 2, 3 } }
        );
        return id;
    }

    [Fact]
    public async Task Approving_a_review_grants_the_attempts_method_and_deletes_the_pictures()
    {
        var user = await LinkedUserAsync("review-ok", G1);
        var id = await ReviewAttemptAsync(user, G1, AttemptMethods.Screenshot);

        Assert.Equal(ReviewResult.Done, await Service().DecideReviewAsync(id, true, null, "owner"));

        Assert.Equal(VerificationMethods.Screenshot, (await Sp.GetRequiredService<IGovernorVerification>().GetAsync(user))!.Method);
        Assert.Equal(AttemptStatuses.Passed, await StatusAsync(id));
        Assert.Equal(0, await Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM verification_images WHERE attempt_id = @id", new { id }));
        Assert.Equal(ReviewResult.NotInReview, await Service().DecideReviewAsync(id, true, null, "owner")); // decided once
    }

    [Fact]
    public async Task Rejecting_a_review_grants_nothing_and_rejects_its_claim()
    {
        var (_, claimant, attempt, claimId) = await ClaimAsync("review-no");
        await Db.ExecuteAsync("UPDATE verification_attempts SET status = 'review' WHERE id = @id", new { id = attempt.Id });

        Assert.Equal(ReviewResult.Done, await Service().DecideReviewAsync(attempt.Id, false, "not them", "owner"));

        Assert.Null(await Sp.GetRequiredService<IGovernorVerification>().GetAsync(claimant));
        Assert.Equal(AttemptStatuses.Failed, await StatusAsync(attempt.Id));
        Assert.Equal(GovernorClaimStatus.Rejected, (await Sp.GetRequiredService<GovernorClaimStore>().GetAsync(claimId))!.Status);
    }

    [Fact]
    public async Task The_sweep_deletes_old_pictures_ends_expired_and_orphaned_attempts_and_keeps_waiting_ones()
    {
        var user = await LinkedUserAsync("sweep", G1);
        var store = Sp.GetRequiredService<VerificationAttemptStore>();
        var waiting = await ReviewAttemptAsync(user, G1, AttemptMethods.Screenshot);
        await Db.ExecuteAsync("UPDATE verification_images SET delete_after_utc = @past WHERE attempt_id = @waiting", new { past = DateTime.UtcNow.AddMinutes(-1), waiting });
        var expired = await store.InsertAsync(user, G1, AttemptMethods.RenameCode, "AAAA", null, DateTime.UtcNow.AddHours(-2), DateTime.UtcNow.AddHours(-1));
        var orphan = await store.InsertAsync(user, G2, AttemptMethods.RenameCode, "BBBB", null, DateTime.UtcNow, DateTime.UtcNow.AddHours(1));
        var old = await store.InsertAsync(user, G1, AttemptMethods.RenameCode, "CCCC", null, DateTime.UtcNow.AddDays(-90), DateTime.UtcNow.AddDays(-90));
        await Db.ExecuteAsync("UPDATE verification_attempts SET status = 'failed', decided_utc = @past WHERE id = @old", new { past = DateTime.UtcNow.AddDays(-60), old });
        var sweep = new VerificationAttemptSweep(store, Sp.GetRequiredService<GovernorClaimStore>(), Sp.GetRequiredService<ISettings>(), Sp.GetRequiredService<ISiteSettingsService>(), TimeProvider.System);

        var counts = await sweep.RunOnceAsync(CancellationToken.None);

        Assert.Equal(1, counts.Images);
        Assert.True(counts.Expired >= 1);
        Assert.True(counts.Cancelled >= 1);
        Assert.Equal(1, counts.Old);
        Assert.Equal(AttemptStatuses.Expired, await StatusAsync(expired));
        Assert.Equal(AttemptStatuses.Cancelled, await StatusAsync(orphan));
        Assert.Equal(AttemptStatuses.Review, await StatusAsync(waiting));
        Assert.Null(await StatusAsync(old));
    }

    [Fact]
    public async Task The_review_queue_source_counts_attempts_waiting_for_a_look()
    {
        var user = await LinkedUserAsync("queue", G1);
        var source = Sp.GetServices<Kingshot_Utils.Features.AdminSite.INeedsYouSource>().Single(s => s.Group == "review");
        Assert.Empty(await source.ListAsync(DateTime.UtcNow, CancellationToken.None));
        await ReviewAttemptAsync(user, G1, AttemptMethods.Screenshot);
        var item = Assert.Single(await source.ListAsync(DateTime.UtcNow, CancellationToken.None));
        Assert.Equal("review.attempts", item.Key);
        Assert.Equal(1, item.Count);
        Assert.Equal("/admin/claims", item.Href);
    }
}
