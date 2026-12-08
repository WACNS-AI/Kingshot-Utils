using System.Diagnostics;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Tests.Pages;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Time.Testing;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>
/// One seeded site and one client per kind of visitor, shared by the tests of a class. The site runs on a clock that stands
/// still once the site is set up (<see cref="Clock"/>, also the clock of its memory cache). The page frame keeps what every
/// page needs in caches that lapse on the clock (the settings, the codes badge, the changelog dots, the schedule, the plan
/// rates, the Needs-you badge, the mood), and on a running clock whichever page was measured when one lapsed paid to read it
/// again: the same page counted 3 commands on one run and 10 on the next. On a still clock the warm-up request fills them and
/// they stay filled, so a page's count is its own work every time. The batch writers' timers and the log prunes run on that
/// clock too, so they no longer tick at random: the tests flush the writers at fixed points (<see cref="SiteWriters"/>).
/// </summary>
public sealed class SpeedSite : IAsyncLifetime
{
    /// <summary>The site's clock: real time when the site is set up, then still.</summary>
    public FakeTimeProvider Clock { get; } = new(DateTimeOffset.UtcNow);

    public SeededSite Site { get; private set; } = null!;
    public HttpClient Guest { get; private set; } = null!;
    public AdminSession Owner { get; private set; } = null!;
    public UserSession User { get; private set; } = null!;

    /// <summary>The name of this site's own throwaway database (what its SQL commands are tagged with).</summary>
    public string DatabaseName => new MySqlConnectionStringBuilder(Site.Factory.DefaultConnectionString).Database;

    public async Task InitializeAsync()
    {
        Site = await SeededSite.CreateAsync(factory =>
            factory.ConfigureTestServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.Configure<MemoryCacheOptions>(o => o.Clock = new StillClock(Clock));
            })
        );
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
        // Seeding took real time; the site's clock catches up once (anything due then runs now, before any measurement) and
        // then stays where it is.
        Clock.SetUtcNow(DateTimeOffset.UtcNow);
        Guest = Site.Guest();
        Owner = await Site.OwnerAsync();
        User = await Site.UserAsync();
    }

#pragma warning disable CS0618 // MemoryCacheOptions.Clock is the memory cache's only clock seam
    /// <summary>The memory cache's clock, read from <see cref="Clock"/>.</summary>
    private sealed class StillClock(TimeProvider time) : Microsoft.Extensions.Internal.ISystemClock
    {
        public DateTimeOffset UtcNow => time.GetUtcNow();
    }
#pragma warning restore CS0618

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
    public static Task OpenAsync(SpeedSite env, RouteSample sample) => OpenAsync(env, sample, null);

    /// <summary>
    /// Opens the page as <see cref="OpenAsync(SpeedSite, RouteSample)"/>; with <paramref name="trace"/> the request carries that
    /// trace id (its <c>traceparent</c> header), so the site's commands for it are tagged with it.
    /// </summary>
    public static async Task OpenAsync(SpeedSite env, RouteSample sample, ActivityTraceId? trace)
    {
        var url = RouteCatalog.UrlFor(sample, env.Site);
        var client = sample.Access switch
        {
            PageAccess.Owner => env.Owner.Client,
            PageAccess.User => env.User.Client,
            _ => env.Guest,
        };
        if (trace is { } t)
            client.DefaultRequestHeaders.TryAddWithoutValidation(TraceParent, $"00-{t.ToHexString()}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        try
        {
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
        finally
        {
            if (trace is not null)
                client.DefaultRequestHeaders.Remove(TraceParent);
        }
    }

    private const string TraceParent = "traceparent";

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
    /// How long the site must run no SQL before a timed request (three polls, about 40 ms). The query ceilings wait about
    /// 140 ms, because one stray command changes a count; a time is another matter. A page's median on CI is 4 ms and the
    /// slowest is under 40 ms against ceilings of 250 ms, the median of five absorbs a request that shared the database
    /// with a late command, and the writers, whose rows are the follow-up work, are flushed before every timed request.
    /// The longer wait cost about a second a page, and this class runs alone: 100 pages held a CI shard's four threads
    /// for 109 s.
    /// </summary>
    private const int TimingSettlePolls = 3;

    /// <summary>
    /// The median of five timed requests, after one warm-up. Before each timed request the writers are flushed and the site
    /// waited out; that happens outside the stopwatch, because the writers' timers would otherwise add SQL inside the
    /// measured request. The stopwatch covers the request as the client sees it, reading the whole body.
    /// </summary>
    public static async Task<int> MedianMsAsync(SpeedSite env, RouteSample sample, QueryCounter counter)
    {
        await OpenAsync(env, sample); // the warm-up: its commands are not counted, so nothing waits on them here

        var times = new List<double>(5);
        for (var i = 0; i < 5; i++)
        {
            await SiteWriters.FlushAsync(env);
            await counter.WaitForQuietAsync(TimingSettlePolls);

            var clock = Stopwatch.StartNew();
            await OpenAsync(env, sample);
            clock.Stop();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        times.Sort();
        return (int)Math.Round(times[2]);
    }

    private static Task<int> CountAsync(SpeedSite env, RouteSample sample, QueryCounter counter) =>
        counter.CountedAsync(() => SiteWriters.FlushAsync(env), trace => OpenAsync(env, sample, trace));
}
