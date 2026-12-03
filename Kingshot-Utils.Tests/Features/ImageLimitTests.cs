using System.Net;
using Kingshot_Utils.Images;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class ImageLimitTests
{
    [Fact]
    public async Task Image_requests_have_their_own_limit()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ImagePerIpPermitsPerMinute = 30 });
        var client = f.CreateClient();
        var link = "/img/" + new string('a', ImageStore.HashLength);

        for (var i = 0; i < 30; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.GetAsync(link)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync(link)).StatusCode);
    }

    [Fact]
    public void ImageStore_drops_when_full_and_forgets_the_key()
    {
        // Local only touches the queue and the remembered links, so the store's other dependencies are not needed.
        var store = new ImageStore(null!, null!, null!, TimeProvider.System);
        for (var i = 0; i < 2000; i++)
            Assert.NotNull(store.Local($"https://api.mightpulse.com/img/{i}.png"));
        Assert.Equal(2000, store.PendingCount);

        const string overflow = "https://api.mightpulse.com/img/overflow.png";
        var hash = ImageStore.Hash(overflow);

        // The page still gets its link; the write is dropped without an exception, and the link is forgotten so the
        // next view can queue it again.
        Assert.Equal("/img/" + hash, store.Local(overflow));
        Assert.Equal(2000, store.PendingCount);
        Assert.False(store.IsKnown(hash));
    }
}
