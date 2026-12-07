using Kingshot_Utils.Features.GiftCodes;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>An owner-added gift-code source must never reach loopback, private or link-local hosts (the same guard as the proxy-list download).</summary>
public class GiftCodeFetcherAddressTests
{
    [Theory]
    [InlineData("http://127.0.0.1:9/codes")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://10.0.0.5/codes")]
    [InlineData("http://[::1]:9/codes")]
    public async Task The_fetcher_refuses_loopback_private_and_link_local_sources(string url)
    {
        using var handler = GiftCodesServiceCollectionExtensions.FetcherHandler();
        using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync(url));
        Assert.Equal("not a public address", ex.InnerException?.Message);
    }

    [Fact]
    public void The_fetcher_follows_no_redirects_itself_and_ignores_environment_proxies()
    {
        using var handler = GiftCodesServiceCollectionExtensions.FetcherHandler();
        Assert.False(handler.AllowAutoRedirect);
        Assert.False(handler.UseProxy);
    }
}
