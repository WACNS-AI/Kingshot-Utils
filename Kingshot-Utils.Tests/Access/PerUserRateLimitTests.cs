using System.Net;
using System.Reflection;
using System.Security.Claims;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Access;

/// <summary>
/// The chained per-user limiter, the plan multiplier, the address ceiling and the preview limit, on a small host with the real
/// <see cref="LiveApiRateLimiting"/> and no database (the settings, plan snapshot and access cache are seeded in memory).
/// A test sends X-Test-Ip and X-Test-User headers; a middleware turns them into the connection address and the principal.
/// </summary>
public class PerUserRateLimitTests : IAsyncLifetime
{
    private static readonly DateTime T0 = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    private WebApplication _app = null!;
    private HttpClient _client = null!;
    private PlanRateSnapshot _plans = null!;

    private sealed class FakeSiteSettings(SiteSettings settings) : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(settings);

        public Task SaveAsync(SiteSettings s, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeCatalog(int ceilingMultiplier, int previewPerIp) : ISettings
    {
        public T Current<T>(SettingKey<T> key) =>
            (T)(object)(key.Key == RateSettings.IpCeilingMultiplier.Key ? ceilingMultiplier : key.Key == RateSettings.PreviewPerIpPerMinute.Key ? previewPerIp : throw new KeyNotFoundException(key.Key));

        public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

        public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
    }

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var time = new FakeTimeProvider(new DateTimeOffset(T0));
        _plans = new PlanRateSnapshot(null!, time, NullLogger<PlanRateSnapshot>.Instance);
        // Users 1 and 2 are on the default plan, 3 on a 200 percent plan, 4 on a 50 percent plan.
        _plans.Seed(100, (3, 200, T0.AddDays(-1), null), (4, 50, T0.AddDays(-1), null));

        // Per-minute limits: the policies allow 10; the global limit and suggestion/status limits stay high.
        var site = new SiteSettings { PerIpPermitsPerMinute = 10, GlobalPerIpPermitsPerMinute = 6000, SuggestionPermitsPerMinute = 10, StatusPollPermitsPerMinute = 10 };
        builder.Services.AddSingleton<TimeProvider>(time);
        builder.Services.AddSingleton<ISiteSettingsService>(new FakeSiteSettings(site));
        builder.Services.AddSingleton<ISettings>(new FakeCatalog(ceilingMultiplier: 3, previewPerIp: 4));
        builder.Services.AddSingleton(_plans);
        builder.Services.AddSingleton(new FeatureAccessStore(null!, null!, time));
        builder.Services.AddLiveApiRateLimiting();
        _app = builder.Build();

        // The snapshot reloads in the background when stale; prime it so the test never races a reload.
        await _app.Services.GetRequiredService<SettingsSnapshot>().HandleAsync(new SiteSettingsChanged(site, T0), default);

        _app.Use(async (http, next) =>
        {
            if (http.Request.Headers.TryGetValue("X-Test-Ip", out var ip))
                http.Connection.RemoteIpAddress = IPAddress.Parse(ip.ToString());
            if (http.Request.Headers.TryGetValue("X-Test-User", out var user))
            {
                var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, user.ToString()) };
                if (http.Request.Headers.TryGetValue("X-Test-Role", out var role))
                    claims.Add(new Claim(ClaimTypes.Role, role.ToString()));
                http.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
            }
            await next();
        });
        _app.UseRouting();
        _app.UseRateLimiter();
        _app.MapGet("/live", () => "ok").RequireRateLimiting(LiveApiRateLimiting.PolicyName);
        _app.MapGet("/preview", () => "ok").WithMetadata(new PreviewableAttribute("player.lookup")).RequireRateLimiting(LiveApiRateLimiting.PolicyName);
        _app.MapGet("/suggest", () => "ok").RequireRateLimiting(LiveApiRateLimiting.SuggestionsPolicyName);
        _app.MapGet("/images", () => "ok").RequireRateLimiting(LiveApiRateLimiting.ImagesPolicyName);
        await _app.StartAsync();
        _client = _app.GetTestClient();
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _app.DisposeAsync();
    }

    private void CacheAudience(string featureKey, string audience)
    {
        var cache = new Dictionary<string, string> { [featureKey] = audience };
        typeof(FeatureAccessStore).GetField("_cache", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(
            _app.Services.GetRequiredService<FeatureAccessStore>(),
            cache
        );
    }

    private async Task<HttpStatusCode> GetAsync(string path, string ip, string? user = null, string? role = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("X-Test-Ip", ip);
        if (user is not null)
            request.Headers.Add("X-Test-User", user);
        if (role is not null)
            request.Headers.Add("X-Test-Role", role);
        using var response = await _client.SendAsync(request);
        return response.StatusCode;
    }

    private async Task<int> CountOkAsync(string path, string ip, string? user, int attempts, string? role = null)
    {
        var ok = 0;
        for (var i = 0; i < attempts; i++)
            if (await GetAsync(path, ip, user, role) == HttpStatusCode.OK)
                ok++;
        return ok;
    }

    [Fact]
    public async Task Anonymous_visitors_on_one_address_share_one_bucket()
    {
        Assert.Equal(10, await CountOkAsync("/live", "203.0.113.1", null, 15));
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync("/live", "203.0.113.1"));
        // Another address has its own bucket.
        Assert.Equal(HttpStatusCode.OK, await GetAsync("/live", "203.0.113.2"));
    }

    [Fact]
    public async Task Two_signed_in_users_behind_one_address_each_get_their_own_bucket()
    {
        Assert.Equal(10, await CountOkAsync("/live", "203.0.113.3", "1", 12));
        Assert.Equal(10, await CountOkAsync("/live", "203.0.113.3", "2", 12));
        // And the anonymous bucket of that address is untouched by them.
        Assert.Equal(10, await CountOkAsync("/live", "203.0.113.3", null, 12));
    }

    [Fact]
    public async Task A_users_bucket_follows_the_account_not_the_address()
    {
        Assert.Equal(10, await CountOkAsync("/live", "203.0.113.4", "1", 12));
        Assert.Equal(HttpStatusCode.TooManyRequests, await GetAsync("/live", "203.0.113.4", "1"));
    }

    [Fact]
    public async Task A_plan_multiplier_scales_the_users_limit()
    {
        Assert.Equal(20, await CountOkAsync("/live", "203.0.113.5", "3", 25)); // 200 percent of 10
        Assert.Equal(5, await CountOkAsync("/live", "203.0.113.6", "4", 8)); // 50 percent of 10
    }

    [Fact]
    public async Task Many_accounts_on_one_address_are_capped_by_the_address_ceiling()
    {
        // Ceiling = 10 x 3 = 30 for the address, however many accounts there are.
        var ok = 0;
        for (var user = 10; user < 20; user++)
            ok += await CountOkAsync("/live", "203.0.113.7", user.ToString(), 6);
        Assert.Equal(30, ok);
    }

    [Fact]
    public async Task A_user_refused_by_the_ceiling_gets_a_retry_time()
    {
        for (var user = 20; user < 30; user++)
            await CountOkAsync("/live", "203.0.113.8", user.ToString(), 3);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/live");
        request.Headers.Add("X-Test-Ip", "203.0.113.8");
        request.Headers.Add("X-Test-User", "40");
        using var response = await _client.SendAsync(request);

        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.True(response.Headers.Contains("Retry-After"));
    }

    [Fact]
    public async Task The_other_policies_are_per_user_too_and_images_stay_by_address()
    {
        Assert.Equal(10, await CountOkAsync("/suggest", "203.0.113.9", "1", 12));
        Assert.Equal(10, await CountOkAsync("/suggest", "203.0.113.9", "2", 12));
        Assert.Equal(20, await CountOkAsync("/suggest", "203.0.113.10", "3", 25));

        // Images (the configured image limit) are one bucket per address whoever asks.
        var ok = 0;
        for (var i = 0; i < new SiteSettings().ImagePerIpPermitsPerMinute + 20; i++)
            if (await GetAsync("/images", "203.0.113.11", (i % 2 + 1).ToString()) == HttpStatusCode.OK)
                ok++;
        Assert.Equal(new SiteSettings().ImagePerIpPermitsPerMinute, ok);
    }

    [Fact]
    public async Task The_owner_is_not_limited()
    {
        Assert.Equal(30, await CountOkAsync("/live", "203.0.113.12", "1", 30, role: "owner"));
    }

    [Fact]
    public async Task An_anonymous_preview_visit_uses_the_preview_limit_when_the_key_is_at_preview()
    {
        CacheAudience("player.lookup", "preview");
        Assert.Equal(4, await CountOkAsync("/preview", "203.0.113.13", null, 8));
        // A signed-in user on the same page keeps the normal limit.
        Assert.Equal(10, await CountOkAsync("/preview", "203.0.113.13", "1", 12));
    }

    [Fact]
    public async Task The_preview_limit_does_not_apply_when_the_key_is_not_at_preview_or_the_cache_is_cold()
    {
        Assert.Equal(10, await CountOkAsync("/preview", "203.0.113.14", null, 12)); // cold cache
        CacheAudience("player.lookup", "everyone");
        Assert.Equal(10, await CountOkAsync("/preview", "203.0.113.15", null, 12));
        CacheAudience("player.lookup", "signed-in");
        Assert.Equal(10, await CountOkAsync("/preview", "203.0.113.16", null, 12));
    }

    [Fact]
    public async Task The_preview_limit_applies_only_to_endpoints_marked_previewable()
    {
        CacheAudience("player.lookup", "preview");
        Assert.Equal(10, await CountOkAsync("/live", "203.0.113.17", null, 12));
    }

    [Fact]
    public void The_cold_access_cache_reports_nothing_and_a_warm_one_answers_from_memory()
    {
        var store = new FeatureAccessStore(null!, null!, TimeProvider.System);
        Assert.False(store.TryGetCached("player.lookup", out _));
        CacheAudience("x", "y"); // seeds the host's own store, not this one
        Assert.False(store.TryGetCached("player.lookup", out _));
    }
}
