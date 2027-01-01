using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Storage;

public class RefreshEndpointTests
{
    private const string Id = "183828662";
    private const string Key = "player:governor:" + Id;
    private const string Page = "/players/" + Id;
    private static readonly DateTimeOffset Start = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    private sealed class Env : IDisposable
    {
        public FakeMightPulseClient Fake { get; } = new();
        public FakeMightPulseClientFactory Factory { get; }
        public FakeTimeProvider Clock { get; } = new(Start);
        public FakeApiKeyStore Keys { get; } = new FakeApiKeyStore().Add(1);
        public SiteFactory Site { get; }

        public Env(bool everyoneMayRefresh = false)
        {
            Factory = new FakeMightPulseClientFactory(Fake);
            Site = TestSignInStartupFilter
                .UseTestSignIn(new SiteFactory())
                .ConfigureTestServices(s =>
                {
                    s.AddSingleton<IMightPulseClientFactory>(Factory);
                    s.AddSingleton<IApiKeyStore>(Keys);
                    s.AddSingleton<TimeProvider>(Clock);
                });
            if (everyoneMayRefresh)
            {
                Site.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>()
                    .SaveAsync("data.refresh", "everyone")
                    .GetAwaiter()
                    .GetResult();
            }

            Fake.Player.Result = Named("Old Name");
        }

        public void Dispose() => Site.Dispose();

        public Task<UserSession> UserAsync(string key = "u1") =>
            UserSession.SignedInAsync(Site, SignInFlowTests.Id("Google", key, name: "Player " + key));

        public IMySqlDb Db => Site.Services.GetRequiredService<IMySqlDb>();
    }

    private static MightPulseResult<PlayerDto> Named(string nick, int age = 0)
    {
        var dto = TestFixtures.Load<PlayerDto>("player_full.json");
        return new(MightPulseStatus.Ok, dto with { Player = dto.Player! with { NickName = nick } }, AgeSeconds: age);
    }

    private static string Loc(HttpResponseMessage r) => r.Headers.Location!.OriginalString;

    private static Task<string> Body(HttpResponseMessage r) => r.Content.ReadAsStringAsync();

    private static Task<HttpResponseMessage> Refresh(UserSession s, string key = Key, string returnUrl = Page) =>
        s.PostFormAsync(Page, "/refresh", new() { ["resourceKey"] = key, ["returnUrl"] = returnUrl });

    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    [Fact]
    public async Task Refresh_rejects_unparseable_resource_key()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        var res = await Refresh(s, "player:governor:abc");
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(1, e.Fake.TotalCalls); // only the form page's own first fetch, never a refresh
    }

    [Theory]
    [InlineData("transfers")]
    [InlineData("transfergroup:2026-11:6")]
    [InlineData("kingdomtransfers:1501:2026-11")]
    [InlineData("alliancefull:1241:ABC")]
    public async Task Refresh_rejects_a_resource_whose_answer_is_never_kept(string key)
    {
        using var e = new Env();
        var s = await e.UserAsync();
        var res = await Refresh(s, key);
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(1, e.Fake.TotalCalls); // only the form page's own first fetch, never a refresh
    }

    [Fact]
    public async Task Refresh_rejects_non_local_return_url()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        foreach (var bad in new[] { "https://evil.example/x", "//evil.example", "/\\evil.example" })
        {
            var res = await Refresh(s, returnUrl: bad);
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        Assert.Equal(1, e.Fake.TotalCalls); // only the form page's own first fetch, never a refresh
    }

    [Fact]
    public async Task Refresh_requires_an_antiforgery_token()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        var res = await s.PostAsync("/refresh", new() { ["resourceKey"] = Key, ["returnUrl"] = "/" });
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(0, e.Fake.TotalCalls);
    }

    [Fact]
    public async Task Guest_cannot_refresh_by_default()
    {
        using var e = new Env();
        var guest = new UserSession(e.Site);
        await guest.GetAsync(Page); // the first fetch is not a refresh
        Assert.Equal(1, e.Fake.Player.Calls);

        e.Clock.Advance(TimeSpan.FromHours(2));
        var res = await Refresh(guest);

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal(Page + "?refreshed=denied", Loc(res));
        Assert.Equal(1, e.Fake.Player.Calls);
    }

    [Fact]
    public async Task Free_user_refresh_updates_copy_for_everyone()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        Assert.Contains("Old Name", await Body(await s.GetAsync(Page)));

        e.Clock.Advance(TimeSpan.FromMinutes(45));
        e.Fake.Player.Result = Named("New Name");
        var res = await Refresh(s);

        Assert.Equal(HttpStatusCode.SeeOther, res.StatusCode);
        Assert.Equal(Page + "?refreshed=1", Loc(res));

        var anon = await Body(await new UserSession(e.Site).GetAsync(Page));
        Assert.Contains("New Name", anon);
        Assert.Contains($"datetime=\"{Iso(e.Clock.GetUtcNow())}\"", anon);
    }

    [Fact]
    public async Task Queued_player_update_reports_pending_and_waits_for_fresh_data()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromMinutes(45));
        e.Fake.Player.Result = Named("Old Name", age: 180_000) with { UpdateQueued = true };

        var res = await Refresh(s);

        Assert.Equal(Page + "?refreshed=pending", Loc(res));
        // The refresh runs inside the lane's deadline: it still waits for MightPulse's update, but only for what the deadline leaves.
        Assert.Equal(new Kingshot_Utils.Settings.SiteSettings().VisitorFetchSeconds - 2, e.Factory.Waits.Last());
        Assert.Equal(
            "pending",
            await e.Db.ExecuteScalarAsync<string>(
                "SELECT outcome FROM refresh_log WHERE resource_key = @key ORDER BY id DESC LIMIT 1",
                new { key = Key }
            )
        );
    }

    [Fact]
    public async Task Second_refresh_within_30_min_returns_wait()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromMinutes(45));
        e.Fake.Player.Result = Named("New Name");
        Assert.EndsWith("refreshed=1", Loc(await Refresh(s)));

        e.Clock.Advance(TimeSpan.FromMinutes(10));
        var calls = e.Fake.Player.Calls;
        var res = await Refresh(s);

        Assert.EndsWith("refreshed=wait", Loc(res));
        Assert.Equal(calls, e.Fake.Player.Calls);
        // The countdown is measured from that one refresh: 30 - 10 = 20 minutes.
        Assert.Contains("Next refresh in 20 min", await Body(await s.GetAsync(Page)));
    }

    [Fact]
    public async Task Owner_refreshes_without_limit()
    {
        using var e = new Env();
        var owner = await AdminSession.SignedInAsync(e.Site);
        await owner.GetAsync(Page);

        for (var i = 0; i < 3; i++)
        {
            e.Fake.Player.Result = Named("Owner " + i);
            var res = await owner.PostFormAsync(Page, "/refresh", new() { ["resourceKey"] = Key, ["returnUrl"] = Page });
            Assert.EndsWith("refreshed=1", Loc(res));
        }

        Assert.Equal(4, e.Fake.Player.Calls);
    }

    [Fact]
    public async Task Refresh_logged_with_user_id()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromMinutes(45));
        await Refresh(s);
        await Refresh(s); // too soon: logged, but never reaches the API

        var rows = (
            await e.Db.QueryAsync<LogRow>(
                "SELECT resource_key AS ResourceKey, user_id AS UserId, outcome AS Outcome FROM refresh_log ORDER BY id"
            )
        ).ToList();
        Assert.Equal(2, rows.Count);
        Assert.Equal((Key, s.UserId, "ok"), (rows[0].ResourceKey, rows[0].UserId, rows[0].Outcome));
        Assert.Equal((Key, s.UserId, "toosoon"), (rows[1].ResourceKey, rows[1].UserId, rows[1].Outcome));

        var stored = await e.Db.ExecuteScalarAsync<long?>(
            "SELECT refreshed_by_user_id FROM stored_resources WHERE resource_key = @k",
            new { k = Key }
        );
        Assert.Equal(s.UserId, stored);
    }

    private sealed class LogRow
    {
        public string ResourceKey { get; set; } = "";
        public long? UserId { get; set; }
        public string Outcome { get; set; } = "";
    }

    [Fact]
    public async Task Hourly_cap_counts_only_attempts_that_reached_the_api()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        var uid = s.UserId!.Value;
        e.Clock.Advance(TimeSpan.FromMinutes(45));
        var now = e.Clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 20; i++)
        {
            await e.Db.ExecuteAsync(
                "INSERT INTO refresh_log (resource_key, user_id, ip, requested_utc, outcome) VALUES (@k, @u, NULL, @t, @o)",
                new
                {
                    k = "player:governor:99999",
                    u = uid,
                    t = now.AddMinutes(-5),
                    o = i < 19 ? "ok" : "toosoon",
                }
            );
        }

        e.Fake.Player.Result = Named("New Name");
        // 19 counted attempts (the blocked row never counts): one more is allowed, the 20th.
        Assert.EndsWith("refreshed=1", Loc(await Refresh(s)));

        e.Clock.Advance(TimeSpan.FromMinutes(31)); // data is old enough again, the hour's allowance is not
        Assert.EndsWith("refreshed=cap", Loc(await Refresh(s)));
    }

    [Fact]
    public async Task Refresh_limit_text_when_no_key_available()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromHours(2));

        e.Site.Services.GetRequiredService<ApiKeyPool>().LeaseOf(1)!.Governor.Block(TimeSpan.FromHours(3));

        var html = await Body(await s.GetAsync(Page));
        // The reason is readable text, not a disabled button.
        Assert.DoesNotMatch("<button[^>]*data-refresh", html);
        Assert.Contains("<span class=\"k-data-status__limit\" data-refresh-limit>Data service busy</span>", html);
    }

    [Fact]
    public async Task Refresh_limit_text_when_every_breaker_is_open()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromHours(2));

        var breaker = e.Site.Services.GetRequiredService<ApiKeyPool>().LeaseOf(1)!.Breaker;
        for (var i = 0; i < 20; i++)
            breaker.RecordFailure();

        Assert.Contains("Data service busy", await Body(await s.GetAsync(Page)));
    }

    [Fact]
    public async Task Guest_sees_sign_in_to_refresh_and_user_sees_enabled_button()
    {
        using var e = new Env();
        await Kingshot_Utils.Tests.Accounts.SignInFlowTests.EnableAsync(e.Site, "Google");
        var guest = new UserSession(e.Site);
        await guest.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromHours(2));

        Assert.Contains("Sign in to refresh", await Body(await guest.GetAsync(Page)));

        var s = await e.UserAsync();
        var html = await Body(await s.GetAsync(Page));
        Assert.Matches("<button[^>]*data-refresh(?![^>]*disabled)[^>]*>", html);
        Assert.Contains($"name=\"resourceKey\" value=\"{Key}\"", html);
    }

    [Fact]
    public async Task The_refresh_button_form_posts_the_fields_the_page_renders()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromMinutes(45));
        e.Fake.Player.Result = Named("New Name");

        // The button is the page's own form (data status partial); posting what it renders refreshes the data.
        var form = RenderedForm.One(await Body(await s.GetAsync(Page)), "/refresh");
        Assert.Equal(["resourceKey", "returnUrl"], form.Offered);
        Assert.Equal(Key, form.ValueOf("resourceKey"));
        var res = await form.SubmitAsync(s);

        Assert.Equal(Page + "?refreshed=1", Loc(res));
        Assert.Contains("New Name", await Body(await new UserSession(e.Site).GetAsync(Page)));
    }

    [Fact]
    public async Task Last_update_shows_absolute_time_element()
    {
        using var e = new Env();
        var html = await Body(await new UserSession(e.Site).GetAsync(Page));
        Assert.Contains($"<time datetime=\"{Iso(Start)}\" data-local", html);
    }

    [Fact]
    public async Task Parallel_refreshes_of_different_resources_cannot_overshoot_the_hourly_cap()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        var now = e.Clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 19; i++) // the cap is 20: one refresh left
        {
            await e.Db.ExecuteAsync(
                "INSERT INTO refresh_log (resource_key, user_id, ip, requested_utc, outcome) VALUES ('player:governor:99999', @u, NULL, @t, 'ok')",
                new { u = s.UserId, t = now.AddMinutes(-5) }
            );
        }

        var gate = new TaskCompletionSource();
        e.Fake.PlayerGate = gate.Task;
        const string otherKey = "player:governor:183828663";
        // One token, fetched first: concurrent form loads would each rotate the antiforgery cookie and invalidate the other's token.
        var token = Regex
            .Match(await Body(await s.GetAsync("/account")), "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"")
            .Groups[1]
            .Value;
        Assert.NotEmpty(token);
        var first = s.PostAsync(
            "/refresh",
            new()
            {
                ["resourceKey"] = Key,
                ["returnUrl"] = Page,
                ["__RequestVerificationToken"] = token,
            }
        );
        var second = s.PostAsync(
            "/refresh",
            new()
            {
                ["resourceKey"] = otherKey,
                ["returnUrl"] = Page,
                ["__RequestVerificationToken"] = token,
            }
        );
        // Let both reach the decision while the first API call is held in flight.
        for (var i = 0; i < 100 && e.Fake.Player.Calls == 0; i++)
            await Task.Delay(50);
        await Task.Delay(500);
        gate.SetResult();
        var results = new[] { Loc(await first), Loc(await second) };

        Assert.Equal(1, e.Fake.Player.Calls);
        Assert.Single(results, r => r.EndsWith("refreshed=1"));
        Assert.Single(results, r => r.EndsWith("refreshed=cap"));
    }

    [Theory]
    [InlineData(MightPulseStatus.Pending, "pending")]
    [InlineData(MightPulseStatus.NotFound, "notfound")]
    public async Task Pending_and_not_found_refreshes_are_neutral_but_still_spend_the_allowance(MightPulseStatus status, string flag)
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromHours(2));
        var now = e.Clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 19; i++) // the cap is 20: one refresh left
        {
            await e.Db.ExecuteAsync(
                "INSERT INTO refresh_log (resource_key, user_id, ip, requested_utc, outcome) VALUES ('player:governor:99999', @u, NULL, @t, 'ok')",
                new { u = s.UserId, t = now.AddMinutes(-5) }
            );
        }

        e.Fake.Player.Result = new(status);

        var res = await Refresh(s);
        Assert.EndsWith("refreshed=" + flag, Loc(res));

        var outcome = await e.Db.ExecuteScalarAsync<string>("SELECT outcome FROM refresh_log ORDER BY id DESC LIMIT 1");
        Assert.Equal(flag, outcome);

        // It reached the API, so it spent the last refresh of the hour (the stored copy is still old enough to refresh again).
        e.Clock.Advance(TimeSpan.FromMinutes(1));
        var calls = e.Fake.Player.Calls;
        Assert.EndsWith("refreshed=cap", Loc(await Refresh(s)));
        Assert.Equal(calls, e.Fake.Player.Calls);

        var html = await Body(await s.GetAsync(Page + "?refreshed=" + flag));
        var message = html[html.IndexOf("data-refresh-result", StringComparison.Ordinal)..];
        message = message[..message.IndexOf("</span>", StringComparison.Ordinal)];
        Assert.DoesNotContain("busy", message);
    }

    [Fact]
    public async Task Refresh_uses_access_panel()
    {
        using var e = new Env(everyoneMayRefresh: true);
        var guest = new UserSession(e.Site);
        await guest.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromHours(2));
        e.Fake.Player.Result = Named("Guest Refreshed");
        Assert.EndsWith("refreshed=1", Loc(await Refresh(guest)));
        Assert.Equal(
            1,
            await e.Db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM refresh_log WHERE user_id IS NULL AND is_owner = 0 AND resource_key = @k",
                new { k = Key }
            )
        );

        // The default plan's hourly allowance (20) is counted per IP: fill it and the guest is capped.
        var now = e.Clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 19; i++)
        {
            await e.Db.ExecuteAsync(
                "INSERT INTO refresh_log (resource_key, user_id, ip, is_owner, requested_utc, outcome) VALUES ('player:governor:99999', NULL, NULL, 0, @t, 'ok')",
                new { t = now.AddMinutes(-1) }
            );
        }

        e.Clock.Advance(TimeSpan.FromHours(1) - TimeSpan.FromMinutes(30)); // past the wait, still inside the hour of the filler rows
        e.Fake.Player.Result = Named("Again");
        Assert.EndsWith("refreshed=cap", Loc(await Refresh(guest)));

        // Back to the default audience, the same guest is turned away.
        await e.Site.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>().SaveAsync("data.refresh", "signed-in");
        Assert.EndsWith("refreshed=denied", Loc(await Refresh(guest)));
    }

    [Fact]
    public async Task Owner_rows_do_not_consume_the_guest_by_ip_allowance()
    {
        using var e = new Env(everyoneMayRefresh: true);
        var guest = new UserSession(e.Site);
        await guest.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromHours(2));
        var now = e.Clock.GetUtcNow().UtcDateTime;
        for (var i = 0; i < 30; i++) // the owner's break-glass refreshes: user_id NULL, same (absent) IP
        {
            await e.Db.ExecuteAsync(
                "INSERT INTO refresh_log (resource_key, user_id, ip, is_owner, requested_utc, outcome) VALUES ('player:governor:99999', NULL, NULL, 1, @t, 'ok')",
                new { t = now.AddMinutes(-5) }
            );
        }

        e.Fake.Player.Result = Named("Guest Refreshed");
        Assert.EndsWith("refreshed=1", Loc(await Refresh(guest)));

        e.Clock.Advance(TimeSpan.FromMinutes(1));
        var owner = await AdminSession.SignedInAsync(e.Site);
        await owner.PostFormAsync(Page, "/refresh", new() { ["resourceKey"] = Key, ["returnUrl"] = Page });
        Assert.Equal(
            1,
            await e.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM refresh_log WHERE is_owner = 1 AND resource_key = @k", new { k = Key })
        );
    }

    [Fact]
    public async Task Kvk_block_refreshes_the_scores_resource_when_scores_exist()
    {
        using var e = new Env();
        e.Fake.Kvk.Returns(TestFixtures.Load<KvkDto>("kvk.json"));
        e.Fake.KvkScores.Returns(TestFixtures.Load<KvkScoresDto>("kvk_scores.json"));
        var s = await e.UserAsync();
        await s.GetAsync("/kvk/1241");
        e.Clock.Advance(TimeSpan.FromHours(2));

        var html = await Body(await s.GetAsync("/kvk/1241"));
        Assert.Contains("name=\"resourceKey\" value=\"kvkscores:1241\"", html);
        Assert.DoesNotContain("value=\"kvk:1241\"", html);
    }

    [Fact]
    public async Task Blocked_refresh_reason_is_text_not_a_disabled_button()
    {
        using var e = new Env();
        var s = await e.UserAsync();
        await s.GetAsync(Page);
        e.Clock.Advance(TimeSpan.FromMinutes(45));
        e.Fake.Player.Result = Named("New Name");
        Assert.EndsWith("refreshed=1", Loc(await Refresh(s)));
        e.Clock.Advance(TimeSpan.FromMinutes(10));

        var html = await Body(await s.GetAsync(Page));

        Assert.Contains("<span class=\"k-data-status__limit\" data-refresh-limit>Next refresh in 20 min</span>", html);
        Assert.DoesNotMatch("data-refresh[^>]*disabled", html);
    }
}
