using System.Net;
using System.Net.Http.Headers;
using Kingshot_Utils.Features.Images;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Images;

public class ImageStoreTests
{
    private const string Avatar = "https://got-global-avatar.akamaized.net/avatar/a.png";
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3];

    private sealed class Env : IDisposable
    {
        public RoutingHttpHandler Web { get; } = new();
        public SiteFactory Site { get; }

        public Env()
        {
            Site = new SiteFactory()
                .WithConfig("Jobs:Enabled", "false")
                .ConfigureTestServices(s => s.AddHttpClient(ImageStore.ClientName).ConfigurePrimaryHttpMessageHandler(() => Web));
            _ = Site.Server;
        }

        public ImageStore Store => Site.Services.GetRequiredService<ImageStore>();

        public void Serve(string url, byte[] bytes, string type = "image/png") =>
            Web.On(
                url,
                _ => new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent(bytes) { Headers = { ContentType = new MediaTypeHeaderValue(type) } },
                }
            );

        public void Dispose() => Site.Dispose();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("/assets/x.png")]
    [InlineData("javascript:alert(1)")]
    [InlineData("ftp://x/y.png")]
    public void Local_refuses_anything_but_absolute_http(string? source)
    {
        using var env = new Env();
        Assert.Null(env.Store.Local(source));
    }

    [Fact]
    public async Task Image_is_fetched_once_stored_and_served_from_our_own_link()
    {
        using var env = new Env();
        env.Serve(Avatar, Png);
        var link = env.Store.Local(Avatar)!;
        Assert.Matches("^/img/[0-9a-f]{40}$", link);

        var client = env.Site.CreateClient();
        var first = await client.GetAsync(link);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("image/png", first.Content.Headers.ContentType!.MediaType);
        Assert.Equal(Png, await first.Content.ReadAsByteArrayAsync());
        Assert.Contains("max-age", first.Headers.CacheControl!.ToString());

        var second = await client.GetAsync(link);
        Assert.Equal(Png, await second.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, env.Web.CountFor(Avatar)); // the second view came from the database
    }

    [Fact]
    public async Task Hosts_not_allowed_svg_and_oversized_images_are_refused()
    {
        using var env = new Env();
        var settings = env.Site.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { ImageMaxKilobytes = 1 });
        const string elsewhere = "https://evil.example/x.png";
        const string svg = "https://api.mightpulse.com/assets/icons/x.svg";
        const string big = "https://api.mightpulse.com/assets/icons/big.png";
        env.Serve(elsewhere, Png);
        env.Serve(svg, "<svg/>"u8.ToArray(), "image/svg+xml");
        env.Serve(big, new byte[2048]);

        var client = env.Site.CreateClient();
        foreach (var url in new[] { elsewhere, svg, big })
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(env.Store.Local(url))).StatusCode);
        Assert.Equal(0, env.Web.CountFor(elsewhere)); // never even asked
    }

    [Fact]
    public async Task Unknown_or_malformed_links_are_not_found()
    {
        using var env = new Env();
        var client = env.Site.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/img/" + new string('a', 40))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/img/not-a-hash")).StatusCode);
    }
}
