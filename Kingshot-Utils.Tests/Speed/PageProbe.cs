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
                // The summary caches (traffic, usage, crawler) keep a result for this many seconds, and a measured request
                // that lands on a cache miss does the whole query, so a page's count would depend on the clock. Zero runs
                // the full work on every request, which is the case the ceiling must hold for.
                SummaryCacheSeconds = 0,
                GlobalPerIpPermitsPerMinute = SiteSettings.MaxGlobalPerIpPermitsPerMinute,
                PerIpPermitsPerMinute = SiteSettings.MaxPerIpPermitsPerMinute,
                // The log writers prune their old rows on their first timer tick after start (then hourly), and that
                // DELETE can land in whichever page is being measured. Zero keeps the rows instead, which is what the
                // setting itself says it does, so no prune runs during measurement.
                RequestLogRetentionDays = 0,
                SiteRequestLogRetentionDays = 0,
                ApiCallLogRetentionDays = 0,
                ErrorLogRetentionDays = 0,
                AppLogRetentionDays = 0,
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

    /// <summary>The commands one request causes, after a warm-up request whose writes and follow-up work are done.</summary>
    public static async Task<int> QueriesAsync(SpeedSite env, RouteSample sample, QueryCounter counter) =>
        (await RepeatedQueriesAsync(env, sample, counter, 1))[0];

    /// <summary>The commands each of <paramref name="runs"/> measured requests causes, after one warm-up request.</summary>
    public static async Task<int[]> RepeatedQueriesAsync(SpeedSite env, RouteSample sample, QueryCounter counter, int runs)
    {
        await CountAsync(env, sample, counter);
        var counts = new int[runs];
        for (var i = 0; i < runs; i++)
            counts[i] = await CountAsync(env, sample, counter);
        return counts;
    }

    /// <summary>
    /// The median of five timed requests, after one warm-up. Before each timed request the writers are flushed and the site
    /// waited out; that happens outside the stopwatch, because the writers' timers would otherwise add SQL inside the
    /// measured request. The stopwatch covers the request as the client sees it, reading the whole body.
    /// </summary>
    public static async Task<int> MedianMsAsync(SpeedSite env, RouteSample sample, QueryCounter counter)
    {
        await CountAsync(env, sample, counter);

        var times = new List<double>(5);
        for (var i = 0; i < 5; i++)
        {
            await SiteWriters.FlushAsync(env);
            await counter.WaitForQuietAsync();

            var clock = Stopwatch.StartNew();
            await OpenAsync(env, sample);
            clock.Stop();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        return (int)Math.Round(times[2]);
    }

    private static Task<int> CountAsync(SpeedSite env, RouteSample sample, QueryCounter counter) =>
        counter.CountedAsync(() => SiteWriters.FlushAsync(env), () => OpenAsync(env, sample));
}
