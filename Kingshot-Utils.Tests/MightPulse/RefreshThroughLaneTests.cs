using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>
/// The Refresh button hands its refresh to the visitor lane and waits only within the page's budget. Time is the fake clock, and
/// "the press did not hold the page" is shown by what happened (the redirect arrived with <c>refreshed=pending</c> while the outside
/// call was still held), never by a stopwatch.
/// </summary>
public class RefreshThroughLaneTests
{
    private const string Id = "183828662";
    private const string Key = "player:governor:" + Id;
    private const string Page = "/players/" + Id;
    private static readonly DateTimeOffset Start = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    private sealed class Env : IDisposable
    {
        public FakeMightPulseClient Fake { get; } = new();
        public FakeMightPulseClientFactory Factory { get; }
        public FakeTimeProvider Clock { get; } = new(Start);
        public SiteFactory Site { get; }

        public Env(Func<SiteSettings, SiteSettings>? settings = null)
        {
            Factory = new FakeMightPulseClientFactory(Fake);
            Site = TestSignInStartupFilter
                .UseTestSignIn(new SiteFactory())
                .ConfigureTestServices(s =>
                {
                    s.AddSingleton<IMightPulseClientFactory>(Factory);
                    s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
                    s.AddSingleton<TimeProvider>(Clock);
                });
            var service = Site.Services.GetRequiredService<ISiteSettingsService>();
            var current = service.GetAsync().GetAwaiter().GetResult() with { LiveWaitSeconds = 1 };
            service.SaveAsync(settings?.Invoke(current) ?? current).GetAwaiter().GetResult();
            Fake.Player.Result = Named("Old Name");
        }

        public IMySqlDb Db => Site.Services.GetRequiredService<IMySqlDb>();

        public VisitorFetchLane Lane => Site.Services.GetRequiredService<VisitorFetchLane>();

        public Task<UserSession> UserAsync(string key = "u1") =>
            UserSession.SignedInAsync(Site, SignInFlowTests.Id("Google", key, name: "Player " + key));

        /// <summary>A signed-in visitor who has seen the page (so a stored copy exists) and whose copy is old enough to refresh.</summary>
        public async Task<UserSession> ReadyToRefreshAsync()
        {
            var s = await UserAsync();
            await s.GetAsync(Page);
            Clock.Advance(TimeSpan.FromMinutes(45));
            return s;
        }

        public async Task<string?> OutcomeAsync(string key = Key) =>
            await Db.ExecuteScalarAsync<string>(
                "SELECT outcome FROM refresh_log WHERE resource_key = @key ORDER BY id DESC LIMIT 1",
                new { key }
            );

        public async Task<int> InFlightRowsAsync() =>
            await Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM refresh_log WHERE outcome = 'inflight'");

        /// <summary>
        /// Lets the press's wait run out: once <paramref name="started"/> holds (the outside call is in flight, so nothing has spent any of
        /// the budget yet) the fake clock moves on until the request has answered. A request that reaches its budget later (a slow
        /// runner) gets another move, at most once every two real seconds, so the fake clock never runs on past the fetch's own
        /// deadline; only Eventually's cap ends the wait.
        /// </summary>
        public async Task RunOutTheBudgetAsync(Func<bool> started, Task request)
        {
            Assert.True(await Eventually.UntilAsync(started));
            var lastMove = System.Diagnostics.Stopwatch.StartNew();
            var moved = false;
            Assert.True(
                await Eventually.UntilAsync(() =>
                {
                    if (request.IsCompleted)
                        return true;
                    if (!moved || lastMove.Elapsed > TimeSpan.FromSeconds(2))
                    {
                        Clock.Advance(TimeSpan.FromMilliseconds(1250));
                        moved = true;
                        lastMove.Restart();
                    }

                    return false;
                }),
                "the press never gave up waiting"
            );
        }

        public void Dispose() => Site.Dispose();
    }

    private static readonly Regex TokenPattern = new("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"");

    /// <summary>One token fetched before the press, so a form load never runs (and never starts a fetch) after the clock has moved.</summary>
    private static async Task<Task<HttpResponseMessage>> PressAsync(UserSession s, string key = Key, string returnUrl = Page, string formUrl = "/account")
    {
        var html = await (await s.GetAsync(formUrl)).Content.ReadAsStringAsync();
        var token = TokenPattern.Match(html).Groups[1].Value;
        Assert.NotEmpty(token);
        return s.PostAsync(
            "/refresh",
            new()
            {
                ["resourceKey"] = key,
                ["returnUrl"] = returnUrl,
                ["__RequestVerificationToken"] = token,
            }
        );
    }

    private static async Task<HttpResponseMessage> RefreshAsync(UserSession s, string key = Key) => await await PressAsync(s, key);

    private static MightPulseResult<PlayerDto> Named(string nick)
    {
        var dto = TestFixtures.Load<PlayerDto>("player_full.json");
        return new(MightPulseStatus.Ok, dto with { Player = dto.Player! with { NickName = nick } });
    }

    private static string Loc(HttpResponseMessage r) => r.Headers.Location!.OriginalString;

    private static Task<string> Body(HttpResponseMessage r) => r.Content.ReadAsStringAsync();

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>A refresh left running: the outside call is held and the press has answered with its "still updating" redirect.</summary>
    private static async Task<(HttpResponseMessage Answer, TaskCompletionSource Answered)> HeldPressAsync(Env e, UserSession s)
    {
        var answered = Gate();
        e.Fake.PlayerGate = answered.Task;
        var before = e.Fake.Player.Calls;
        var press = await PressAsync(s);
        await e.RunOutTheBudgetAsync(() => e.Fake.Player.Calls > before, press);
        return (await press, answered);
    }

    [Fact]
    public async Task A_fast_refresh_behaves_as_today()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        e.Fake.Player.Result = Named("New Name");

        var res = await RefreshAsync(s);

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal(Page + "?refreshed=1", Loc(res));
        Assert.Equal("ok", await e.OutcomeAsync());
        Assert.Equal(0, await e.InFlightRowsAsync());
        Assert.Contains("New Name", await Body(await new UserSession(e.Site).GetAsync(Page)));
        // A finished refresh has nothing to poll for.
        var page = await Body(await s.GetAsync(Loc(res)));
        Assert.Contains("data-refresh-result=\"1\"", page);
        Assert.DoesNotContain("data-fetching-key", page);
    }

    [Fact]
    public async Task A_slow_refresh_returns_within_the_budget_as_pending()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();

        var (res, answered) = await HeldPressAsync(e, s);

        // The press answered while the outside call was still held: it did not wait for the refresh.
        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal(Page + "?refreshed=pending", Loc(res));
        Assert.False(answered.Task.IsCompleted);
        Assert.True(e.Lane.InFlight(Key));
        Assert.Equal("inflight", await e.OutcomeAsync());

        answered.SetResult();
        Assert.True(await Eventually.UntilAsync(async () => await e.OutcomeAsync() == "ok"));
    }

    [Fact]
    public async Task The_log_row_is_finished_when_the_fetch_ends()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        e.Fake.Player.Result = Named("New Name");
        var (_, answered) = await HeldPressAsync(e, s);
        Assert.Equal("inflight", await e.OutcomeAsync());

        answered.SetResult(); // the request is long gone: the lane's continuation finishes the row

        Assert.True(await Eventually.UntilAsync(async () => await e.OutcomeAsync() == "ok"), "the row never left inflight");
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(Key)));
        Assert.Contains("New Name", await Body(await new UserSession(e.Site).GetAsync(Page)));
    }

    [Theory]
    [InlineData(MightPulseStatus.NotFound, "notfound")]
    [InlineData(MightPulseStatus.Pending, "pending")]
    [InlineData(MightPulseStatus.Unavailable, "failed")]
    public async Task The_log_row_ends_in_the_outcome_the_direct_refresh_gave(MightPulseStatus status, string outcome)
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        e.Fake.Player.Result = new(status);
        var (_, answered) = await HeldPressAsync(e, s);

        answered.SetResult();

        Assert.True(await Eventually.UntilAsync(async () => await e.OutcomeAsync() == outcome), "the row did not get its outcome");
        Assert.Equal(0, await e.InFlightRowsAsync());
    }

    [Fact]
    public async Task A_refresh_still_waits_for_the_update_but_only_for_what_the_deadline_leaves()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        e.Fake.Player.Result = Named("New Name");

        Assert.Equal(Page + "?refreshed=1", Loc(await RefreshAsync(s)));

        // The first view (a plain miss) sent no wait; the refresh sent the lane's deadline less two seconds, never the full 60.
        Assert.Equal(new SiteSettings().VisitorFetchSeconds - 2, e.Factory.Waits.Last());
        Assert.Null(e.Factory.Waits.First());
    }

    [Theory]
    [InlineData(60, 20, 18)]
    [InlineData(60, 75, 60)]
    [InlineData(10, 20, 10)]
    [InlineData(60, 3, 1)]
    [InlineData(60, 2, null)]
    [InlineData(60, 0, null)]
    public void The_wait_inside_a_deadline_is_bounded_by_what_is_left(int asked, int leftSeconds, int? expected)
    {
        Assert.Equal(expected, ResilientMightPulseClient.BoundedWait(asked, TimeSpan.FromSeconds(leftSeconds)));
    }

    [Fact]
    public async Task A_refresh_that_comes_back_with_the_update_still_queued_is_followed_up_and_polled()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        e.Fake.Player.Result = Named("Old Name") with { UpdateQueued = true };
        var callsBefore = e.Fake.Player.Calls;

        var res = await RefreshAsync(s);

        Assert.Equal(Page + "?refreshed=pending", Loc(res));
        Assert.Equal("pending", await e.OutcomeAsync());
        // The finished update is picked up by a fetch the background queue makes later: a call beyond the refresh's own.
        Assert.True(
            await Eventually.UntilAsync(() => e.Fake.Player.Calls > callsBefore + 1),
            "no follow-up fetch was queued"
        );
        // And the page polls like for a refresh in flight (the status stays pending while the follow-up is queued or running).
        var page = await Body(await s.GetAsync(Loc(res)));
        Assert.Contains($"data-fetching-key=\"{Key}\"", page);
    }

    [Fact]
    public async Task A_full_lane_reports_busy()
    {
        using var e = new Env(s => s with { VisitorLaneCapacity = SiteSettings.MinVisitorLaneCapacity });
        var s = await e.ReadyToRefreshAsync();
        var hold = new TaskCompletionSource<MightPulseResult<object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        for (var n = 1; n <= SiteSettings.MinVisitorLaneCapacity; n++)
            Assert.NotNull(e.Lane.TryStart(new PlayerResource("9000" + n, PlayerIdType.GovernorId), (_, _) => hold.Task));
        var calls = e.Fake.Player.Calls;

        var res = await RefreshAsync(s);

        Assert.Equal(Page + "?refreshed=nokey", Loc(res));
        Assert.Equal("nokey", await e.OutcomeAsync());
        Assert.Equal(0, await e.InFlightRowsAsync());
        Assert.Equal(calls, e.Fake.Player.Calls);
        hold.SetResult(new(MightPulseStatus.Ok));
        Assert.True(await Eventually.UntilAsync(() => e.Lane.PendingCount == 0));
    }

    [Fact]
    public async Task A_visitor_at_their_cap_reports_busy()
    {
        using var e = new Env(s => s with { VisitorLanePerVisitor = SiteSettings.MinVisitorLanePerVisitor });
        var s = await e.ReadyToRefreshAsync();
        var hold = new TaskCompletionSource<MightPulseResult<object>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.NotNull(
            e.Lane.TryStart(new PlayerResource("90001", PlayerIdType.GovernorId), (_, _) => hold.Task, owner: "user:" + s.UserId)
        );

        var res = await RefreshAsync(s);

        Assert.Equal(Page + "?refreshed=nokey", Loc(res));
        Assert.Equal("nokey", await e.OutcomeAsync());
        Assert.Equal(0, await e.InFlightRowsAsync());
        hold.SetResult(new(MightPulseStatus.Ok));
        Assert.True(await Eventually.UntilAsync(() => e.Lane.PendingCount == 0));
    }

    [Fact]
    public async Task The_pending_flash_carries_the_fetching_key()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        var (res, answered) = await HeldPressAsync(e, s);

        var page = await Body(await s.GetAsync(Loc(res)));

        var flash = Regex.Match(page, "<span[^>]*data-refresh-result=\"pending\"[^>]*>[^<]*</span>").Value;
        Assert.NotEmpty(flash);
        Assert.Contains($"data-fetching-key=\"{Key}\"", flash);
        Assert.Contains("data-poll-seconds=\"2\"", flash);
        Assert.Contains("data-poll-max=\"30\"", flash);
        Assert.Contains("data-stalled-text=\"", flash);
        Assert.Contains("Still updating", flash);
        // Without scripts the page reloads itself, to the page without the flag.
        Assert.Matches($"<noscript><meta http-equiv=\"refresh\" content=\"2; url={Page}\" ?/></noscript>", page);

        // The key is read once: a reload of the same address no longer says the refresh is running.
        var again = await Body(await s.GetAsync(Loc(res)));
        Assert.Contains("data-refresh-result=\"pending\"", again);
        Assert.DoesNotContain("data-fetching-key", again);
        Assert.DoesNotContain("http-equiv=\"refresh\"", again);
        answered.SetResult();
    }

    [Fact]
    public async Task The_status_stays_pending_while_the_refresh_runs_even_though_a_stored_copy_exists_and_turns_ready_after()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        var (_, answered) = await HeldPressAsync(e, s);

        var running = await Body(await s.GetAsync("/refresh/status?resourceKey=" + Key));
        Assert.Contains("\"state\":\"pending\"", running);

        answered.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(Key)));
        Assert.Contains("\"state\":\"ready\"", await Body(await s.GetAsync("/refresh/status?resourceKey=" + Key)));
    }

    [Fact]
    public async Task Allowance_checks_are_unchanged()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        e.Fake.Player.Result = Named("New Name");
        Assert.Equal(Page + "?refreshed=1", Loc(await RefreshAsync(s)));
        var calls = e.Fake.Player.Calls;

        // Too soon: the stored copy is fresh again.
        e.Clock.Advance(TimeSpan.FromMinutes(10));
        Assert.Equal(Page + "?refreshed=wait", Loc(await RefreshAsync(s)));
        Assert.Equal("toosoon", await e.OutcomeAsync());

        // The hourly cap: the copy is old enough, the allowance is spent.
        e.Clock.Advance(TimeSpan.FromMinutes(31));
        var now = e.Clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 19; i++)
        {
            await e.Db.ExecuteAsync(
                "INSERT INTO refresh_log (resource_key, user_id, ip, requested_utc, outcome) VALUES ('player:governor:99999', @u, NULL, @t, 'ok')",
                new { u = s.UserId, t = now.AddMinutes(-5) }
            );
        }

        Assert.Equal(Page + "?refreshed=cap", Loc(await RefreshAsync(s)));
        Assert.Equal("cap", await e.OutcomeAsync());

        // A guest is not allowed by default.
        var guest = new UserSession(e.Site);
        Assert.Equal(Page + "?refreshed=denied", Loc(await await PressAsync(guest, formUrl: Page)));
        Assert.Equal("denied", await e.OutcomeAsync());

        // None of the refused presses reached the outside call, started a fetch or left a row inflight.
        Assert.Equal(calls, e.Fake.Player.Calls);
        Assert.Equal(0, e.Lane.PendingCount);
        Assert.Equal(0, e.Lane.OwnerEntries);
        Assert.Equal(0, await e.InFlightRowsAsync());
    }

    [Fact]
    public async Task A_second_press_during_a_running_refresh_does_not_start_a_second_call()
    {
        using var e = new Env();
        var s = await e.ReadyToRefreshAsync();
        var (_, answered) = await HeldPressAsync(e, s);
        var calls = e.Fake.Player.Calls;

        // The copy is still the old one, so the rule allows it; the lane joins the fetch already running for the key.
        var other = await e.UserAsync("u2");
        var second = await PressAsync(other);
        await e.RunOutTheBudgetAsync(() => true, second);

        Assert.Equal(Page + "?refreshed=pending", Loc(await second));
        Assert.Equal(calls, e.Fake.Player.Calls);
        answered.SetResult();
        Assert.True(await Eventually.UntilAsync(async () => await e.InFlightRowsAsync() == 0), "a row was left inflight");
    }
}
