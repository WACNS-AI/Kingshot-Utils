using System.Net;
using Kingshot_Utils.Features.GiftCodes.Sources;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>
/// The fetcher obeys robots.txt for every fetch, except one the owner marked as permitted by the site's owner: that one
/// fetch skips robots.txt and says so, and every other fetch (the same host included) is still held to it.
/// </summary>
public class GiftCodeFetcherRobotsTests
{
    private const string Api = "https://kingshot.net/api/gift-codes";
    private const string OtherApi = "https://kingshot.net/api/other";
    private const string Robots = "https://kingshot.net/robots.txt";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static (GiftCodeFetcher Fetcher, RoutingHttpHandler Web) New()
    {
        var web = new RoutingHttpHandler()
            .On(Robots, HttpStatusCode.OK, "User-agent: *\nAllow: /\nDisallow: /api/\n", "text/plain")
            .On(Api, HttpStatusCode.OK, RoutingHttpHandler.Fixture("giftcodes_kingshotnet_api.json"), "application/json")
            .On(OtherApi, HttpStatusCode.OK, "{}", "application/json");
        return (new GiftCodeFetcher(new Factory(web), new FakeTimeProvider(GiftCodeEnv.T0)), web);
    }

    [Fact]
    public async Task A_permitted_fetch_skips_robots_and_reports_it()
    {
        var (fetcher, web) = New();

        var result = await fetcher.FetchAsync(Api, Timeout, robotsPermission: true, CancellationToken.None);

        Assert.Equal(FetchOutcome.Ok, result.Outcome);
        Assert.True(result.RobotsSkipped);
        Assert.Contains("KS27TGS", result.Body);
        Assert.Equal(0, web.CountFor(Robots)); // robots.txt is not even asked for
        // The normal request details: the honest User-Agent.
        Assert.Contains(GiftCodeFetcher.RobotsToken, web.Requests.Single().Headers.UserAgent.ToString());
    }

    [Fact]
    public async Task Without_permission_robots_still_blocks_the_same_page_and_the_rest_of_the_host()
    {
        var (fetcher, web) = New();
        await fetcher.FetchAsync(Api, Timeout, robotsPermission: true, CancellationToken.None);

        var same = await fetcher.FetchAsync(Api, Timeout, CancellationToken.None);
        var other = await fetcher.FetchAsync(OtherApi, Timeout, robotsPermission: false, CancellationToken.None);

        Assert.Equal((FetchOutcome.Unavailable, false), (same.Outcome, same.RobotsSkipped));
        Assert.Equal(FetchOutcome.Unavailable, other.Outcome);
        Assert.Equal("robots.txt does not allow this page", other.Error);
        Assert.Equal(1, web.CountFor(Api)); // only the permitted fetch reached the page
        Assert.Equal(0, web.CountFor(OtherApi));
    }

    [Fact]
    public async Task A_permitted_fetch_is_still_refused_by_a_block_or_a_challenge()
    {
        var (fetcher, web) = New();
        web.On(Api, HttpStatusCode.Forbidden, "<html>Forbidden</html>");

        var result = await fetcher.FetchAsync(Api, Timeout, robotsPermission: true, CancellationToken.None);

        Assert.Equal(FetchOutcome.Unavailable, result.Outcome);
    }
}
