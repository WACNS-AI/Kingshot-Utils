using System.Net;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Storage;

public class AdminDataPageTests
{
    private const string Id = "183828662";
    private const string PlayerKey = "player:governor:" + Id;
    private const string Page = "/players/" + Id;
    private static readonly DateTimeOffset Start = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    private sealed class Env : IDisposable
    {
        public FakeMightPulseClient Fake { get; } = new();
        public FakeTimeProvider Clock { get; } = new(Start);
        public SiteFactory Site { get; }

        public Env()
        {
            Site = TestSignInStartupFilter
                .UseTestSignIn(new SiteFactory())
                .ConfigureTestServices(s =>
                {
                    s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(Fake));
                    s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
                    s.AddSingleton<TimeProvider>(Clock);
                });
            var dto = TestFixtures.Load<PlayerDto>("player_full.json");
            Fake.Player.Result = new(MightPulseStatus.Ok, dto);
        }

        public void Dispose() => Site.Dispose();

        public StoredResourceStore Store => Site.Services.GetRequiredService<StoredResourceStore>();

        public Task Seed(string key, TimeSpan age) =>
            Store.SaveAsync(
                new StoredCopy(
                    key,
                    JsonSerializer.Serialize(new PlayerDto(), MightPulseJson.Options),
                    MightPulseStatus.Ok,
                    Clock.GetUtcNow() - age,
                    0,
                    null,
                    null
                )
            );
    }

    private static string Loc(HttpResponseMessage r) => r.Headers.Location!.OriginalString;

    private static Task<string> Body(HttpResponseMessage r) => r.Content.ReadAsStringAsync();

    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    [Fact]
    public async Task Requires_owner()
    {
        using var e = new Env();
        var anon = new UserSession(e.Site);
        var res = await anon.GetAsync("/admin/data");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin", Loc(res));

        await e.Seed(PlayerKey, TimeSpan.Zero);
        var user = await UserSession.SignedInAsync(e.Site, SignInFlowTests.Id("Google", "plain", name: "Plain"));
        Assert.NotEqual(HttpStatusCode.OK, (await user.GetAsync("/admin/data")).StatusCode);
        var post = await user.PostFormAsync("/account", "/admin/data/delete", new() { ["resourceKey"] = PlayerKey });
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);
        Assert.NotNull(await e.Store.GetAsync(PlayerKey));
    }

    [Fact]
    public async Task Shows_counts_by_kind_and_oldest_newest()
    {
        using var e = new Env();
        await e.Seed("player:governor:1", TimeSpan.FromHours(5));
        await e.Seed("player:governor:2", TimeSpan.FromHours(1));
        await e.Seed("kingdom:7", TimeSpan.FromHours(3));
        var owner = await AdminSession.SignedInAsync(e.Site);

        var html = await Body(await owner.GetAsync("/admin/data"));

        Assert.Contains("data-stored-count=\"3\"", html);
        Assert.Contains("data-kind=\"player\" data-kind-count=\"2\"", html);
        Assert.Contains("data-kind=\"kingdom\" data-kind-count=\"1\"", html);
        Assert.Contains("datetime=\"" + Iso(Start - TimeSpan.FromHours(5)) + "\"", html); // oldest
        Assert.Contains("datetime=\"" + Iso(Start - TimeSpan.FromHours(1)) + "\"", html); // newest
        Assert.DoesNotContain("data-resource-key=", html);
        Assert.DoesNotContain("data-browse", html);
    }

    [Fact]
    public async Task Summary_does_not_read_stored_payloads_even_with_an_old_search_link()
    {
        using var e = new Env();
        await e.Seed("kingdom:7", TimeSpan.Zero);
        await e.Seed(PlayerKey, TimeSpan.FromHours(1));
        var owner = await AdminSession.SignedInAsync(e.Site);
        // In this disposable test database, any listing or payload-size scan now fails.
        await e.Site.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("ALTER TABLE stored_resources DROP COLUMN payload");

        var response = await owner.GetAsync("/admin/data?q=kingdom:");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await Body(response);

        Assert.Contains("data-stored-count=\"2\"", html);
        Assert.Contains("data-kind=\"player\" data-kind-count=\"1\"", html);
        Assert.Contains("data-kind=\"kingdom\" data-kind-count=\"1\"", html);
        Assert.DoesNotContain("data-resource-key=", html);
    }

    [Fact]
    public async Task Summary_is_reused_until_one_minute_has_elapsed()
    {
        using var e = new Env();
        await e.Seed("player:governor:1", TimeSpan.Zero);
        var owner = await AdminSession.SignedInAsync(e.Site);

        Assert.Contains("data-stored-count=\"1\"", await Body(await owner.GetAsync("/admin/data")));
        await e.Seed("kingdom:7", TimeSpan.Zero);
        e.Clock.Advance(TimeSpan.FromSeconds(59));
        Assert.Contains("data-stored-count=\"1\"", await Body(await owner.GetAsync("/admin/data")));

        e.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Contains("data-stored-count=\"2\"", await Body(await owner.GetAsync("/admin/data")));
    }

    [Fact]
    public async Task Empty_summary_has_zero_copies_and_no_date_range()
    {
        using var e = new Env();
        var owner = await AdminSession.SignedInAsync(e.Site);
        var response = await owner.GetAsync("/admin/data");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await Body(response);
        Assert.Contains("data-stored-count=\"0\"", html);
        Assert.DoesNotContain("data-stored-range", html);
        Assert.DoesNotContain("data-kind=", html);
    }

    [Fact]
    public async Task Owner_refresh_ignores_cooldown()
    {
        using var e = new Env();
        var owner = await AdminSession.SignedInAsync(e.Site);
        await owner.GetAsync(Page); // fetched and stored just now
        Assert.Equal(1, e.Fake.Player.Calls);

        var res = await owner.PostFormAsync("/admin/data", "/admin/data/refresh", new() { ["resourceKey"] = PlayerKey });

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/admin/data?done=refreshed", Loc(res));
        Assert.Equal(2, e.Fake.Player.Calls); // no minimum age for the owner
    }

    [Fact]
    public async Task A_transfer_answer_cannot_be_refreshed_here_either()
    {
        using var e = new Env();
        var owner = await AdminSession.SignedInAsync(e.Site);

        var res = await owner.PostFormAsync("/admin/data", "/admin/data/refresh", new() { ["resourceKey"] = new TransfersResource().Key });

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.Equal(0, e.Fake.TotalCalls);
    }

    [Fact]
    public async Task Admin_refresh_works_when_data_refresh_is_off_but_the_public_endpoint_refuses_the_owner()
    {
        using var e = new Env();
        await e.Site.Services.GetRequiredService<Kingshot_Utils.Features.Access.FeatureAccessStore>().SaveAsync("data.refresh", "off");
        var settings = e.Site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { HomeKingdomId = 5, HomeAllianceTag = "ABC" });
        var owner = await AdminSession.SignedInAsync(e.Site);
        await owner.GetAsync(Page); // fetched and stored just now

        var calls = e.Fake.Player.Calls;
        Assert.Equal(
            "/admin/data?done=refreshed",
            Loc(await owner.PostFormAsync("/admin/data", "/admin/data/refresh", new() { ["resourceKey"] = PlayerKey }))
        );
        Assert.Equal(calls + 1, e.Fake.Player.Calls);

        var home = await owner.PostFormAsync("/admin/data", "/admin/data/refresh-home", new());
        Assert.StartsWith("/admin/data?done=home&r=", Loc(home));
        Assert.Equal(1, e.Fake.Kingdom.Calls);

        var before = e.Fake.Player.Calls;
        var publicRes = await owner.PostFormAsync(Page, "/refresh", new() { ["resourceKey"] = PlayerKey, ["returnUrl"] = Page });
        Assert.EndsWith("refreshed=denied", Loc(publicRes));
        Assert.Equal(before, e.Fake.Player.Calls);
    }

    [Fact]
    public async Task Rejects_an_unparseable_resource_key()
    {
        using var e = new Env();
        var owner = await AdminSession.SignedInAsync(e.Site);
        foreach (var action in new[] { "refresh", "delete" })
        {
            var res = await owner.PostFormAsync("/admin/data", "/admin/data/" + action, new() { ["resourceKey"] = "player:governor:abc" });
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        Assert.Equal(0, e.Fake.TotalCalls);
    }

    [Fact]
    public async Task Delete_removes_the_copy_and_it_is_not_served_from_memory_afterwards()
    {
        using var e = new Env();
        var owner = await AdminSession.SignedInAsync(e.Site);
        await owner.GetAsync(Page); // fetched, stored and held in memory
        await owner.GetAsync(Page);
        Assert.Equal(1, e.Fake.Player.Calls);

        var res = await owner.PostFormAsync("/admin/data", "/admin/data/delete", new() { ["resourceKey"] = PlayerKey });
        Assert.Equal("/admin/data?done=deleted", Loc(res));
        Assert.Null(await e.Store.GetAsync(PlayerKey));

        await owner.GetAsync(Page);
        Assert.Equal(2, e.Fake.Player.Calls); // had it come from memory, the API would not have been asked
    }

    [Fact]
    public async Task Delete_all_requires_typed_confirmation()
    {
        using var e = new Env();
        await e.Seed("player:governor:1", TimeSpan.Zero);
        await e.Seed("kingdom:7", TimeSpan.Zero);
        var owner = await AdminSession.SignedInAsync(e.Site);

        foreach (var typed in new[] { "", "delete", "yes" })
        {
            var refused = await owner.PostFormAsync("/admin/data", "/admin/data/delete-all", new() { ["confirm"] = typed });
            Assert.Equal("/admin/data?error=confirm", Loc(refused));
        }

        Assert.Equal(2, (await e.Store.StatsAsync()).Count);

        await owner.GetAsync(Page); // memory holds the player after this
        var res = await owner.PostFormAsync("/admin/data", "/admin/data/delete-all", new() { ["confirm"] = "DELETE" });
        Assert.Equal("/admin/data?done=deleted-all", Loc(res));
        Assert.Equal(0, (await e.Store.StatsAsync()).Count);

        var calls = e.Fake.Player.Calls;
        await owner.GetAsync(Page);
        Assert.Equal(calls + 1, e.Fake.Player.Calls); // memory was cleared too
    }

    [Fact]
    public async Task Refresh_home_refreshes_all_home_resources()
    {
        using var e = new Env();
        var settings = e.Site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { HomeKingdomId = 5, HomeAllianceTag = "ABC" });
        var owner = await AdminSession.SignedInAsync(e.Site);

        var res = await owner.PostFormAsync("/admin/data", "/admin/data/refresh-home", new());

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/admin/data?done=home&r=", Loc(res));
        Assert.Equal(1, e.Fake.Kingdom.Calls);
        Assert.Equal(1, e.Fake.Alliance.Calls);
        Assert.Equal(1, e.Fake.Kvk.Calls);
        Assert.Equal(1, e.Fake.KvkScores.Calls);
        Assert.Equal(1, e.Fake.Events.Calls);

        var html = await Body(await owner.GetAsync(Loc(res)));
        Assert.Contains("data-home-result=\"kingdom:5\"", html);
    }

    [Fact]
    public async Task Refresh_home_without_a_home_kingdom_does_nothing()
    {
        using var e = new Env();
        var owner = await AdminSession.SignedInAsync(e.Site);
        var res = await owner.PostFormAsync("/admin/data", "/admin/data/refresh-home", new());
        Assert.Equal("/admin/data?done=nohome", Loc(res));
        Assert.Equal(0, e.Fake.TotalCalls);
    }
}
