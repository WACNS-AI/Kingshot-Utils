using System.Net;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>
/// The database goes away while the site runs: a page whose own data cannot be read ends in the branded error page, the
/// health probe says "down", a blocked-address list that cannot load lets visitors through, and an outage is not a query
/// per request.
/// </summary>
public class OutageTests
{
    /// <summary>The fault wrappers the site resolves, so a test can switch the outage on after the site has started.</summary>
    private sealed class Outage
    {
        public FaultyMySqlDb Faulty { get; set; } = null!;

        public RecordingMySqlDb Recording { get; set; } = null!;
    }

    // Starts with the database answering (so the site boots), and goes down only when the test takes it down.
    private static SiteFactory Site(Outage outage, FakeTimeProvider clock, Func<string, bool>? fails = null) =>
        new SiteFactory()
            .WithEnvironment("Production")
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<TimeProvider>(clock);
                s.AddSingleton<IMySqlDb>(sp =>
                {
                    outage.Faulty = new FaultyMySqlDb(new MySqlDb(sp.GetRequiredService<DbOptions>()), fails ?? (_ => true))
                    {
                        Broken = false,
                    };
                    outage.Recording = new RecordingMySqlDb(outage.Faulty);
                    return outage.Recording;
                });
            });

    // No redirects: a sign-in redirect would otherwise end on a 200 page and look like the site is fine.
    private static HttpClient Anonymous(SiteFactory f) =>
        f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

    /// <summary>
    /// Takes the database down. The fake clock never moves on its own, so a settings cache warmed at start-up would
    /// otherwise answer every request: it is expired first, through the clock, not through the site's code.
    /// </summary>
    private static void TakeDatabaseDown(Outage outage, FakeTimeProvider clock)
    {
        // The flag first: a background read that runs between the two steps then fails rather than caching settings that
        // stay valid for another cache lifetime.
        outage.Faulty.Broken = true;
        clock.Advance(SiteSettingsService.CacheLifetime);
    }

    private static async Task AssertBrandedErrorPageAsync(HttpResponseMessage res)
    {
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Contains("id=\"main\"", html);
        Assert.Contains("class=\"k-topbar\"", html); // the v2 shell, built from the defaults while settings cannot be read
        Assert.Contains("data-status-page=\"error\"", html);
    }

    /// <summary>Statements the site sent for its configuration, access rules and blocked list (the reads an outage must not repeat).</summary>
    private static int ConfigReads(Outage outage) =>
        outage.Recording.Statements.Count(sql =>
            sql.Contains("site_settings", StringComparison.Ordinal)
            || sql.Contains("feature_access", StringComparison.Ordinal)
            || sql.Contains("ip_blocks", StringComparison.Ordinal)
        );

    private static int SettingsReads(Outage outage) =>
        outage.Recording.Statements.Count(sql => sql.Contains("SELECT json FROM site_settings", StringComparison.Ordinal));

    [Fact]
    public async Task Database_down_from_the_first_request_gives_the_branded_error_page()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var outage = new Outage();
        using var f = Site(outage, clock);
        var client = Anonymous(f);
        TakeDatabaseDown(outage, clock);

        var res = await client.GetAsync("/");

        await AssertBrandedErrorPageAsync(res);
        Assert.True(
            res.Headers.TryGetValues("X-Frame-Options", out var frame) && frame.Contains("DENY"),
            "security headers on the error page"
        );
    }

    [Fact]
    public async Task A_signed_in_visitor_still_gets_the_branded_error_page_when_the_database_goes_down()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var outage = new Outage();
        using var f = TestSignInStartupFilter.UseTestSignIn(Site(outage, clock));
        var session = await UserSession.SignedInAsync(
            f,
            Kingshot_Utils.Tests.Accounts.SignInFlowTests.Id("Google", "outage-user", name: "Outage")
        );
        TakeDatabaseDown(outage, clock);

        var res = await session.GetAsync("/");

        await AssertBrandedErrorPageAsync(res);
    }

    [Fact]
    public async Task Database_down_does_not_block_healthz()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var outage = new Outage();
        using var f = Site(outage, clock);
        var client = Anonymous(f);
        TakeDatabaseDown(outage, clock);

        var res = await client.GetAsync("/healthz");
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal("down", body.GetProperty("db").GetString());
    }

    [Fact]
    public async Task An_outage_is_not_a_query_per_request()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var outage = new Outage();
        using var f = Site(outage, clock);
        var client = Anonymous(f);

        // Counted before the outage starts: a read a background job makes while the outage is starting is then counted too.
        var configBefore = ConfigReads(outage);
        var settingsBefore = SettingsReads(outage);
        TakeDatabaseDown(outage, clock);

        await AssertBrandedErrorPageAsync(await client.GetAsync("/"));
        Assert.True(SettingsReads(outage) > settingsBefore, "the outage should have cost at least one settings read");
        var configAfterFirst = ConfigReads(outage);
        Assert.True(configAfterFirst > configBefore);

        // The clock does not move, so every further request is inside the failure window.
        for (var i = 0; i < 10; i++)
            await AssertBrandedErrorPageAsync(await client.GetAsync("/"));

        Assert.Equal(configAfterFirst, ConfigReads(outage));
    }

    [Fact]
    public async Task The_site_recovers_when_the_database_returns()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var outage = new Outage();
        using var f = Site(outage, clock);
        var client = Anonymous(f);
        TakeDatabaseDown(outage, clock);
        await AssertBrandedErrorPageAsync(await client.GetAsync("/"));

        outage.Faulty.Broken = false;
        clock.Advance(SiteSettingsService.FailureLifetime);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task A_blocked_list_that_cannot_load_lets_visitors_through()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var outage = new Outage();
        using var f = Site(outage, clock, sql => sql.Contains("ip_blocks", StringComparison.Ordinal));
        var client = Anonymous(f);
        TakeDatabaseDown(outage, clock);

        var res = await client.GetAsync("/privacy");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public void Rate_limiter_source_has_no_blocking_wait()
    {
        var source = File.ReadAllText(Path.Combine(RepoPaths.AppRoot(), "Features", "Access", "LiveApiRateLimiting.cs"));

        Assert.DoesNotContain("GetResult(", source);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}
