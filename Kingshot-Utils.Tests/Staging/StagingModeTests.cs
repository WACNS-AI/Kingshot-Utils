using System.Net;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Sources;
using Kingshot_Utils.Features.Notifications;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Security;
using Kingshot_Utils.Staging;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Staging;

/// <summary>
/// The staging copy of the site (Staging:Enabled, an environment switch): nothing leaves the server as the live site would,
/// no job runs, and every page says STAGING, whatever the copied admin settings say.
/// </summary>
public class StagingModeTests
{
    private static StagingMode On(params string[] allowed) => new(true, allowed);

    private sealed class Answers : HttpMessageHandler
    {
        public int Calls;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    [Theory]
    [InlineData("https://api.mightpulse.com/v1/players/1")]
    [InlineData("https://kingshot-giftcode.centurygame.com/api/redeem")]
    [InlineData("https://fcm.googleapis.com/fcm/send/abc")]
    [InlineData("https://discord.com/api/webhooks/1/x")]
    [InlineData("http://10.0.0.5/")]
    public void On_staging_requests_that_leave_the_server_are_refused(string url)
    {
        Assert.False(On().AllowsRequestTo(new Uri(url)));
        Assert.True(StagingMode.Off.AllowsRequestTo(new Uri(url)));
    }

    [Theory]
    [InlineData("http://127.0.0.1:8080/healthz")]
    [InlineData("http://localhost/")]
    [InlineData("http://[::1]/")]
    public void On_staging_this_machine_is_still_reachable(string url) => Assert.True(On().AllowsRequestTo(new Uri(url)));

    [Fact]
    public void Hosts_the_environment_names_are_let_through_and_nothing_else()
    {
        var staging = StagingMode.FromConfiguration(
            new ConfigurationBuilder()
                .AddInMemoryCollection(
                    new Dictionary<string, string?> { ["Staging:Enabled"] = "true", ["Staging:AllowedHosts"] = " www.google.com , Example.org." }
                )
                .Build()
        );

        Assert.True(staging.Enabled);
        Assert.True(staging.AllowsRequestTo(new Uri("https://www.google.com/recaptcha/api/siteverify")));
        Assert.True(staging.AllowsRequestTo(new Uri("https://example.org/")));
        Assert.False(staging.AllowsRequestTo(new Uri("https://api.mightpulse.com/")));
        Assert.False(staging.AllowsRequestTo(new Uri("https://evil.example.org/")));
        Assert.False(staging.AllowsRequestTo(null));
    }

    [Fact]
    public void Staging_is_off_unless_the_environment_says_so()
    {
        Assert.False(StagingMode.FromConfiguration(new ConfigurationBuilder().Build()).Enabled);
        Assert.False(
            StagingMode
                .FromConfiguration(
                    new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Staging:Enabled"] = "false" }).Build()
                )
                .Enabled
        );
    }

    [Fact]
    public async Task The_guard_refuses_before_the_request_is_sent_on_staging_and_passes_it_on_live()
    {
        var inner = new Answers();
        using (var staging = new HttpClient(new StagingOutboundGuard(On()) { InnerHandler = inner }, disposeHandler: false))
        {
            var ex = await Assert.ThrowsAsync<HttpRequestException>(() => staging.GetAsync("https://api.mightpulse.com/v1/x"));
            Assert.Contains("Staging site", ex.Message);
            Assert.Equal(0, inner.Calls);
        }

        using var live = new HttpClient(new StagingOutboundGuard(StagingMode.Off) { InnerHandler = inner }, disposeHandler: false);
        Assert.Equal(HttpStatusCode.OK, (await live.GetAsync("https://api.mightpulse.com/v1/x")).StatusCode);
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Hand_built_clients_such_as_the_redeem_proxies_are_wrapped_too()
    {
        var inner = new Answers();
        Assert.Same(inner, StagingOutboundGuard.Wrap(inner, StagingMode.Off));
        Assert.Same(inner, StagingOutboundGuard.Wrap(inner, null));

        using var invoker = new HttpMessageInvoker(StagingOutboundGuard.Wrap(inner, On()), disposeHandler: false);
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://kingshot-giftcode.centurygame.com/api/redeem");
        await Assert.ThrowsAsync<HttpRequestException>(() => invoker.SendAsync(request, CancellationToken.None));
        Assert.Equal(0, inner.Calls);
    }

    private static readonly string[] OutwardClients =
    [
        MightPulseClientFactory.HttpClientName,
        "api-key-test",
        Kingshot_Utils.MightPulse.Site.MightPulseSiteSource.ClientName,
        GiftCodeFetcher.ClientName,
        CenturyGamesRedeemer.ClientName,
        RedeemProxySources.ClientName,
        Kingshot_Utils.Features.Images.ImageStore.ClientName,
        RecaptchaValidator.ClientName,
        OutgoingClients.Push,
        OutgoingClients.Discord,
        "any-client-added-later",
    ];

    [Fact]
    public async Task On_the_staging_site_every_named_client_is_cut_off()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false").WithConfig("Staging:Enabled", "true");
        var factory = f.Services.GetRequiredService<IHttpClientFactory>();

        foreach (var name in OutwardClients)
        {
            var ex = await Assert.ThrowsAsync<HttpRequestException>(() => factory.CreateClient(name).GetAsync("https://outside.example.com/"));
            Assert.Contains("Staging site", ex.Message);
        }
    }

    [Fact]
    public async Task On_the_live_site_the_guard_stays_out_of_the_way()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        Assert.False(f.Services.GetRequiredService<StagingMode>().Enabled);
        // The test host answers outside sites offline for this client; the point is that the guard did not refuse it.
        var client = f.Services.GetRequiredService<IHttpClientFactory>().CreateClient(GiftCodeFetcher.ClientName);
        try
        {
            await client.GetAsync("https://outside.example.com/");
        }
        catch (HttpRequestException ex)
        {
            Assert.DoesNotContain("Staging site", ex.Message);
        }
    }

    [Fact]
    public async Task The_staging_site_never_runs_the_background_jobs_even_with_jobs_switched_on()
    {
        using var f = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var db = f.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>();
        await using var node = new MySqlJobLeadership(
            db,
            new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?> { ["Jobs:Enabled"] = "true", ["Staging:Enabled"] = "true" })
                .Build()
        );

        // The lock is free (the site's own jobs are off), yet a staging node never takes it.
        for (var i = 0; i < 3; i++)
            Assert.False(await node.IsLeaderAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Every_page_carries_the_strip_on_staging_and_none_on_live()
    {
        using (var staging = new SiteFactory().WithConfig("Jobs:Enabled", "false").WithConfig("Staging:Enabled", "true"))
        {
            var home = await (await new AdminSession(staging).GetAsync("/")).Content.ReadAsStringAsync();
            Assert.Contains("data-staging=\"true\"", home);
            Assert.Contains("STAGING", home);

            var admin = await AdminSession.SignedInAsync(staging);
            var adminHtml = await (await admin.GetAsync("/admin")).Content.ReadAsStringAsync();
            Assert.Contains("k-adm", adminHtml);
            Assert.Contains("data-staging=\"true\"", adminHtml);
        }

        using var live = new SiteFactory().WithConfig("Jobs:Enabled", "false");
        var liveHome = await (await new AdminSession(live).GetAsync("/")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("data-staging", liveHome);
    }
}
