using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Kingshot_Utils.Access;
using Kingshot_Utils.Controllers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.MightPulse;

/// <summary>
/// GET /refresh/status: where a page's fetch stands, without starting or making any outside call; and the "fetching" notice a
/// page shows while the fetch runs in the background.
/// </summary>
public class RefreshStatusTests
{
    private const string Id = "183828662";
    private const string Page = "/players/" + Id;
    private static readonly string PlayerKey = new PlayerResource(Id, PlayerIdType.GovernorId).Key;

    private sealed class Env : IDisposable
    {
        public FakeMightPulseClient Fake { get; } = new();
        public SiteFactory Site { get; }
        public HttpClient Http { get; }

        public Env(int liveWaitSeconds = 1)
        {
            Site = new SiteFactory().ConfigureTestServices(s =>
            {
                s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(Fake));
                s.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });
            var service = Site.Services.GetRequiredService<ISiteSettingsService>();
            service.SaveAsync(service.GetAsync().GetAwaiter().GetResult() with { LiveWaitSeconds = liveWaitSeconds }).GetAwaiter().GetResult();
            Http = Site.CreateClient(new() { AllowAutoRedirect = false });
            Fake.Player.Result = new(MightPulseStatus.Ok, TestFixtures.Load<PlayerDto>("player_full.json"));
        }

        public VisitorFetchLane Lane => Site.Services.GetRequiredService<VisitorFetchLane>();

        public async Task<(HttpResponseMessage Response, string? State)> StatusAsync(string key)
        {
            var res = await Http.GetAsync("/refresh/status?resourceKey=" + Uri.EscapeDataString(key));
            if (res.StatusCode != HttpStatusCode.OK)
                return (res, null);
            using var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            return (res, json.RootElement.GetProperty("state").GetString());
        }

        public void Dispose()
        {
            Http.Dispose();
            Site.Dispose();
        }
    }

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    [Fact]
    public async Task A_fetch_in_flight_is_pending()
    {
        using var e = new Env();
        var held = Gate();
        e.Fake.PlayerGate = held.Task;
        Assert.NotNull(e.Lane.TryStart(new PlayerResource(Id, PlayerIdType.GovernorId)));
        Assert.True(await Eventually.UntilAsync(() => e.Fake.Player.Calls > 0));

        var (res, state) = await e.StatusAsync(PlayerKey);

        Assert.Equal("pending", state);
        Assert.True(res.Headers.CacheControl?.NoStore);
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));
    }

    [Fact]
    public async Task Data_in_memory_is_ready()
    {
        using var e = new Env();
        Assert.Equal(HttpStatusCode.OK, (await e.Http.GetAsync(Page)).StatusCode);
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));

        Assert.Equal("ready", (await e.StatusAsync(PlayerKey)).State);
    }

    [Fact]
    public async Task A_stored_copy_alone_is_ready()
    {
        using var e = new Env();
        var store = e.Site.Services.GetRequiredService<StoredResourceStore>();
        await store.SaveAsync(new StoredCopy(PlayerKey, "{}", MightPulseStatus.Ok, DateTimeOffset.UtcNow, 0, null, null));

        Assert.Equal("ready", (await e.StatusAsync(PlayerKey)).State);
    }

    [Fact]
    public async Task A_remembered_not_found_is_notfound()
    {
        using var e = new Env();
        e.Fake.Player.Result = new(MightPulseStatus.NotFound);
        await e.Http.GetAsync(Page);
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));

        Assert.Equal("notfound", (await e.StatusAsync(PlayerKey)).State);
    }

    [Fact]
    public async Task A_resource_never_seen_is_unavailable()
    {
        using var e = new Env();

        Assert.Equal("unavailable", (await e.StatusAsync("player:governor:999999999")).State);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nonsense")]
    [InlineData("player:governor:abc")]
    [InlineData("PLAYER:governor:183828662")]
    public async Task An_unparsable_key_is_a_bad_request(string key)
    {
        using var e = new Env();

        var (res, _) = await e.StatusAsync(key);

        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        Assert.True(res.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Status_never_calls_out()
    {
        using var e = new Env();

        foreach (var key in new[] { PlayerKey, "kingdom:1241", "kvkmatchups", "alliance:1241:abc" })
            await e.StatusAsync(key);

        Assert.Equal(0, e.Fake.TotalCalls);
        Assert.Equal(0, e.Lane.PendingCount);
    }

    [Fact]
    public async Task A_resource_the_visitor_may_not_open_is_not_found()
    {
        using var e = new Env();
        var access = e.Site.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync("player.lookup", "off");
        await access.SaveAsync("player.compare", "off");

        var (res, _) = await e.StatusAsync(PlayerKey);

        Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
        Assert.True(res.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task A_site_behind_sign_in_does_not_answer_a_guest()
    {
        using var e = new Env();
        var settings = e.Site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { RequireSignIn = true });
        using var request = new HttpRequestMessage(HttpMethod.Get, "/refresh/status?resourceKey=" + Uri.EscapeDataString(PlayerKey));
        request.Headers.TryAddWithoutValidation("Accept", "application/json");

        var res = await e.Http.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
    }

    [Fact]
    public void Status_has_its_own_rate_limit_policy()
    {
        var action = typeof(RefreshController).GetMethod(nameof(RefreshController.Status))!;
        var policy = (EnableRateLimitingAttribute)Attribute.GetCustomAttribute(action, typeof(EnableRateLimitingAttribute))!;

        Assert.Equal(LiveApiRateLimiting.StatusPolicyName, policy.PolicyName);
        Assert.Equal("refresh-status", LiveApiRateLimiting.StatusPolicyName);
    }

    [Fact]
    public async Task A_fetching_page_carries_the_key_and_poll_settings()
    {
        using var e = new Env();
        var held = Gate();
        e.Fake.PlayerGate = held.Task;

        var body = await (await e.Http.GetAsync(Page)).Content.ReadAsStringAsync();

        Assert.Contains($"data-fetching-key=\"{PlayerKey}\"", body);
        Assert.Contains("data-poll-seconds=\"2\"", body);
        Assert.Contains("data-poll-max=\"30\"", body);
        Assert.Contains("data-unavailable-text=", body);
        Assert.Contains("data-notfound-text=", body);
        Assert.Contains("Fetching the latest data", body);
        Assert.Contains("name=\"retry-after\"", body);
        Assert.Matches(@"<noscript>\s*<meta http-equiv=""refresh"" content=""\d+"" />", body);
        held.SetResult();
        Assert.True(await Eventually.UntilAsync(() => !e.Lane.InFlight(PlayerKey)));
    }

    [Fact]
    public async Task A_ready_page_has_no_fetching_notice_and_no_noscript_refresh()
    {
        using var e = new Env();

        var body = await (await e.Http.GetAsync(Page)).Content.ReadAsStringAsync();

        Assert.DoesNotContain("data-fetching-key", body);
        Assert.DoesNotContain("http-equiv=\"refresh\"", body);
        Assert.DoesNotContain("name=\"retry-after\"", body);
    }

    [Fact]
    public async Task A_pending_answer_from_the_game_api_is_not_a_fetching_notice()
    {
        using var e = new Env();
        e.Fake.Player.Result = new(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(7));

        var body = await (await e.Http.GetAsync(Page)).Content.ReadAsStringAsync();

        Assert.Contains("data-problem=\"Pending\"", body);
        Assert.DoesNotContain("data-fetching-key", body);
        Assert.Contains("name=\"retry-after\"", body);
        Assert.Contains("http-equiv=\"refresh\"", body);
    }
}
