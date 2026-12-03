using System.Diagnostics;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Pages;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>One seeded site and one client per kind of visitor, shared by the tests of a class.</summary>
public sealed class SpeedSite : IAsyncLifetime
{
    public SeededSite Site { get; private set; } = null!;
    public HttpClient Guest { get; private set; } = null!;
    public AdminSession Owner { get; private set; } = null!;
    public UserSession User { get; private set; } = null!;

    /// <summary>The name of this site's own throwaway database (what its SQL commands are tagged with).</summary>
    public string DatabaseName => new MySqlConnectionStringBuilder(Site.Factory.DefaultConnectionString).Database;

    public async Task InitializeAsync()
    {
        Site = await SeededSite.CreateAsync();
        // Every probe request comes from the test host's one address, and a measurement makes hundreds of them, so the
        // per-IP limits (site-wide and per page) would turn the measurement into 429s. The test site takes the largest
        // values those settings allow; the limits themselves are not what is measured.
        var settings = Site.Factory.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(
            (await settings.GetAsync()) with
            {
                GlobalPerIpPermitsPerMinute = SiteSettings.MaxGlobalPerIpPermitsPerMinute,
                PerIpPermitsPerMinute = SiteSettings.MaxPerIpPermitsPerMinute,
            }
        );
        Guest = Site.Guest();
        Owner = await Site.OwnerAsync();
        User = await Site.UserAsync();
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        Guest?.Dispose();
        if (Site is not null)
            await Site.DisposeAsync();
    }
}

/// <summary>Opens a catalog page as its visitor would, and measures it.</summary>
internal static class PageProbe
{
    /// <summary>Opens the page and checks it answers what the catalog says.</summary>
    public static async Task OpenAsync(SpeedSite env, RouteSample sample)
    {
        var url = RouteCatalog.UrlFor(sample, env.Site);
        using var response = sample.Access switch
        {
            PageAccess.Owner => await env.Owner.GetAsync(url),
            PageAccess.User => await env.User.GetAsync(url),
            _ => await env.Guest.GetAsync(url),
        };
        Assert.True(
            RouteCatalog.ExpectedStatus(sample) == (int)response.StatusCode,
            $"{url}: status {(int)response.StatusCode}, expected {RouteCatalog.ExpectedStatus(sample)}"
        );
    }

    /// <summary>The commands one request runs, after a warm-up request whose follow-up work has finished.</summary>
    public static async Task<int> QueriesAsync(SpeedSite env, RouteSample sample, QueryCounter counter) =>
        (await RepeatedQueriesAsync(env, sample, counter, 1))[0];

    /// <summary>The commands each of <paramref name="runs"/> measured requests runs, after one warm-up request.</summary>
    public static async Task<int[]> RepeatedQueriesAsync(SpeedSite env, RouteSample sample, QueryCounter counter, int runs)
    {
        await counter.CountedAsync(() => OpenAsync(env, sample));
        var counts = new int[runs];
        for (var i = 0; i < runs; i++)
            counts[i] = await counter.CountedAsync(() => OpenAsync(env, sample));
        return counts;
    }

    /// <summary>
    /// The median of five timed requests. The warm-up's follow-up work is waited out before the timing starts; the timed
    /// section itself does not wait, and times the request as the client sees it, reading the whole body.
    /// </summary>
    public static async Task<int> MedianMsAsync(SpeedSite env, RouteSample sample, QueryCounter counter)
    {
        await counter.CountedAsync(() => OpenAsync(env, sample));
        await counter.WaitForQuietAsync();

        var times = new List<double>(5);
        for (var i = 0; i < 5; i++)
        {
            var clock = Stopwatch.StartNew();
            await OpenAsync(env, sample);
            clock.Stop();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        return (int)Math.Round(times[2]);
    }
}
