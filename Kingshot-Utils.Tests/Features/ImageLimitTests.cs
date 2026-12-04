using System.Net;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Images;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.Features;

public class ImageLimitTests
{
    /// <summary>Only <see cref="ISiteSettingsService.GetAsync"/> is reached (by the snapshot's background reload); defaults suffice.</summary>
    private sealed class DefaultSettings : ISiteSettingsService
    {
        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(new SiteSettings());

        public Task SaveAsync(SiteSettings settings, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task Image_requests_have_their_own_limit()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { ImagePerIpPermitsPerMinute = 30 });
        var client = f.CreateClient();
        var link = "/img/" + new string('a', ImageStore.HashLength);

        for (var i = 0; i < 30; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await client.GetAsync(link)).StatusCode);

        var refused = await client.GetAsync(link);
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("data-status-page=\"429\"", await refused.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task ImageStore_drops_when_full_and_forgets_the_key()
    {
        // The queue limit comes from the settings snapshot; set it to 100 so the test stays small.
        var snapshot = new SettingsSnapshot(new DefaultSettings(), TimeProvider.System, NullLogger<SettingsSnapshot>.Instance);
        await snapshot.HandleAsync(new SiteSettingsChanged(new SiteSettings { ImageQueueLimit = 100 }, DateTime.UtcNow), default);

        // Local only touches the queue and the remembered links, so the store's other dependencies are not needed.
        var store = new ImageStore(null!, null!, null!, TimeProvider.System, snapshot);
        for (var i = 0; i < 100; i++)
            Assert.NotNull(store.Local($"https://api.mightpulse.com/img/{i}.png"));
        Assert.Equal(100, store.PendingCount);

        const string overflow = "https://api.mightpulse.com/img/overflow.png";
        var hash = ImageStore.Hash(overflow);

        // The page still gets its link; the write is dropped without an exception, and the link is forgotten so the
        // next view can queue it again.
        Assert.Equal("/img/" + hash, store.Local(overflow));
        Assert.Equal(100, store.PendingCount);
        Assert.False(store.IsKnown(hash));
    }
}
