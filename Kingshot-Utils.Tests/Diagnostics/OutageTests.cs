using System.Net;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>
/// The database goes away while the site runs: every page answers with the branded error page, the health probe says
/// "down", a blocked-address list that cannot load lets visitors through, and an outage is not a query per request.
/// </summary>
public class OutageTests
{
    /// <summary>The fault wrappers the site resolves, so a test can switch the outage on after the site has started.</summary>
    private sealed class Outage
    {
        public FaultyMySqlDb Faulty { get; set; } = null!;

        public RecordingMySqlDb Recording { get; set; } = null!;
    }

    // Starts with the database answering (so the site boots), and goes down only when the test sets Broken.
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

    [Fact]
    public async Task Database_down_from_the_first_request_gives_the_branded_error_page()
    {
        var outage = new Outage();
        using var f = Site(outage, new FakeTimeProvider(DateTimeOffset.UtcNow));
        var client = Anonymous(f);
        outage.Faulty.Broken = true;

        var res = await client.GetAsync("/");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.Contains("id=\"main\"", html);
        Assert.Contains("data-status-page=\"error\"", html);
    }

    [Fact]
    public async Task Database_down_does_not_block_healthz()
    {
        var outage = new Outage();
        using var f = Site(outage, new FakeTimeProvider(DateTimeOffset.UtcNow));
        var client = Anonymous(f);
        outage.Faulty.Broken = true;

        var res = await client.GetAsync("/healthz");
        var body = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal("down", body.GetProperty("db").GetString());
    }

    [Fact]
    public async Task An_outage_is_not_a_query_per_request()
    {
        var outage = new Outage();
        using var f = Site(outage, new FakeTimeProvider(DateTimeOffset.UtcNow));
        var client = Anonymous(f);
        outage.Faulty.Broken = true;
        outage.Recording.Statements.Clear();

        for (var i = 0; i < 10; i++)
            await client.GetAsync("/");

        var settingsQueries = outage.Recording.Statements.Count(sql =>
            sql.Contains("SELECT json FROM site_settings", StringComparison.Ordinal)
        );
        Assert.True(settingsQueries <= 1, $"{settingsQueries} settings queries during one outage");
    }

    [Fact]
    public async Task The_site_recovers_when_the_database_returns()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var outage = new Outage();
        using var f = Site(outage, clock);
        var client = Anonymous(f);
        outage.Faulty.Broken = true;
        Assert.Equal(HttpStatusCode.InternalServerError, (await client.GetAsync("/")).StatusCode);

        outage.Faulty.Broken = false;
        clock.Advance(SiteSettingsService.FailureLifetime);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/")).StatusCode);
    }

    [Fact]
    public async Task A_blocked_list_that_cannot_load_lets_visitors_through()
    {
        var outage = new Outage();
        using var f = Site(outage, new FakeTimeProvider(DateTimeOffset.UtcNow), sql => sql.Contains("ip_blocks", StringComparison.Ordinal));
        var client = Anonymous(f);
        outage.Faulty.Broken = true;

        var res = await client.GetAsync("/privacy");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public void Rate_limiter_source_has_no_blocking_wait()
    {
        var source = File.ReadAllText(Path.Combine(RepoRoot(), "Kingshot-Utils", "Access", "LiveApiRateLimiting.cs"));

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
