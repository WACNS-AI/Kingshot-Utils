using System.Runtime.CompilerServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// A disposed test site must be collectable. The suite makes about 2,750 of them in one process; when each one stayed reachable
/// (a file watcher thread, a rate limiter's timer), the process reached 7 GB and the CI runner swapped until tests timed out.
/// </summary>
public class SiteDisposalTests
{
    [Fact]
    public async Task A_disposed_site_is_freed()
    {
        var site = await ServeOnePageAndDisposeAsync();

        for (var i = 0; i < 20 && site.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            await Task.Delay(50);
        }

        Assert.False(site.IsAlive, string.Join(",", Diag.Select(d => d.Item1 + "=" + d.Item2.IsAlive)) + " a disposed site's services are still reachable: something it started outlives it");
    }

    /// <summary>Guards the walk through ASP.NET's pipeline: if a new version hides the middleware's limiter, this says so.</summary>
    [Fact]
    public async Task Both_of_a_sites_rate_limiters_are_found()
    {
        using var site = new SiteFactory();
        using var client = site.CreateClient();
        using var response = await client.GetAsync("/healthz");

        var found = SiteRateLimiters.Find(site.Services.GetRequiredService<IHost>());

        Assert.Equal(2, found.Distinct().Count()); // the global one (also seen through the middleware) and the endpoint one
    }

    private static (string, WeakReference)[] Diag = [];

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static async Task<WeakReference> ServeOnePageAndDisposeAsync()
    {
        using var site = new SiteFactory();
        using var client = site.CreateClient();
        using var response = await client.GetAsync("/healthz");
        Diag = [
            ("factory", new WeakReference(site)),
            ("server", new WeakReference(site.Server)),
            ("lifetime", new WeakReference(site.Services.GetRequiredService<IHostApplicationLifetime>())),
            ("db", new WeakReference(site.Services.GetRequiredService<Kingshot_Utils.Data.IMySqlDb>())),
            ("httpfactory", new WeakReference(site.Services.GetRequiredService<IHttpClientFactory>())),
            ("loggerfactory", new WeakReference(site.Services.GetRequiredService<Microsoft.Extensions.Logging.ILoggerFactory>())),
            ("config", new WeakReference(site.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>())),
            ("cache", new WeakReference(site.Services.GetRequiredService<Microsoft.Extensions.Caching.Memory.IMemoryCache>())),
        ];
        return new WeakReference(site.Services);
    }
}
