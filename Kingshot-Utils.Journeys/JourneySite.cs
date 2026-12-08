using System.Net;
using System.Net.Sockets;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

// CI splits the journeys over parallel machines the same way as the main suite (see TestShards); each shard boots its own sites.
[assembly: TestFramework("Kingshot_Utils.Tests.Infrastructure.ShardedTestFramework", "Kingshot-Utils.Tests")]

namespace Kingshot_Utils.Journeys;

/// <summary>
/// Every journey class takes its site and the browser through this. Each class is its own xUnit collection, so classes run side
/// by side (xunit.runner.json sets how many at once), while the journeys of one class still run one after another.
/// </summary>
public interface IJourney : IClassFixture<JourneySite>, IClassFixture<Browser>;

/// <summary>
/// The seeded site a journey class runs against, held by that class alone from its first journey to its last. Sites are pooled
/// (<see cref="JourneySites"/>): a class takes a free one, or boots a new one when every site is busy with another class, and
/// gives it back when it is done. So two classes never use a site at the same time, and a class finds a site as it did when
/// every class ran one after another on a single site: seeded once, then changed only by the classes that ran on it before. Booting and seeding take a few seconds, which is why sites are reused rather than booted per class.
/// </summary>
public sealed class JourneySite : IAsyncLifetime
{
    private PooledJourneySite? _site;

    private PooledJourneySite Site => _site ?? throw new InvalidOperationException("The journey site has not started.");

    public SeededSite Seeded => Site.Seeded;

    /// <summary>The site's address, for example <c>http://127.0.0.1:51234</c>, without a trailing slash.</summary>
    public string BaseUrl => Site.BaseUrl;

    public async Task InitializeAsync() => _site = await JourneySites.RentAsync();

    public Task DisposeAsync()
    {
        if (Interlocked.Exchange(ref _site, null) is { } site)
            JourneySites.Return(site);
        return Task.CompletedTask;
    }
}

/// <summary>
/// The sites of this test run. A site is booted only when a class asks for one and none is free, so a run boots as many as
/// classes run at once (xunit.runner.json), and every site is disposed when the whole run ends (<see cref="TestRunCleanup"/>).
/// </summary>
internal static class JourneySites
{
    private static readonly Lock Gate = new();
    private static readonly Stack<PooledJourneySite> Free = new();
    private static readonly List<PooledJourneySite> All = [];
    private static bool _cleanupRegistered;

    public static async Task<PooledJourneySite> RentAsync()
    {
        lock (Gate)
        {
            if (Free.TryPop(out var free))
                return free;
            if (!_cleanupRegistered)
            {
                TestRunCleanup.Register(DisposeAllAsync);
                _cleanupRegistered = true;
            }
        }

        var site = await PooledJourneySite.StartAsync();
        lock (Gate)
            All.Add(site);
        return site;
    }

    public static void Return(PooledJourneySite site)
    {
        lock (Gate)
            Free.Push(site);
    }

    private static async Task DisposeAllAsync()
    {
        PooledJourneySite[] all;
        lock (Gate)
        {
            all = [.. All];
            All.Clear();
            Free.Clear();
        }

        Console.WriteLine($"Journey sites booted in this run: {all.Length}");
        foreach (var site in all)
            await site.DisposeAsync();
    }
}

/// <summary>
/// One seeded site served on a real local port, because a browser cannot reach an in-memory test server. Each has its own
/// throwaway database (<see cref="SeededSite"/>).
/// </summary>
internal sealed class PooledJourneySite : IAsyncDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private Task _leases = Task.CompletedTask;

    public SeededSite Seeded { get; private set; } = null!;

    public string BaseUrl { get; private set; } = "";

    public static async Task<PooledJourneySite> StartAsync()
    {
        var site = new PooledJourneySite();
        try
        {
            await site.InitializeAsync();
        }
        catch
        {
            await site.DisposeAsync();
            throw;
        }

        return site;
    }

    private async Task InitializeAsync()
    {
        // Kestrel has to be chosen before the host starts, and the port has to be known then: the seeding code makes its own
        // requests through the factory's client, which must reach the same address (the default would be localhost:80).
        var port = FreeLoopbackPort();
        var address = $"http://127.0.0.1:{port}";
        Seeded = await SeededSite.CreateAsync(factory =>
        {
            factory.UseKestrel(port);
            factory.ClientOptions.BaseAddress = new Uri(address);
        });
        BaseUrl = address;

        // Every page a browser loads comes from this one address, so a whole run would hit the visitor limits (60 page requests
        // and 240 pictures a minute by default) and be cut short with 429 pages. The test site takes the largest values the
        // admin settings allow; the defaults themselves are unchanged.
        var settings = Seeded.Factory.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync(
            (await settings.GetAsync()) with
            {
                GlobalPerIpPermitsPerMinute = SiteSettings.MaxGlobalPerIpPermitsPerMinute,
                PerIpPermitsPerMinute = SiteSettings.MaxPerIpPermitsPerMinute,
                ImagePerIpPermitsPerMinute = SiteSettings.MaxImagePerIpPermitsPerMinute,
            }
        );

        // The seeded claim run is queued and its lease lasts two minutes; the worker interrupts it after that. Journeys run in an order
        // that depends on which classes exist, so the one that follows the run must not depend on how soon it starts: keep the lease alive.
        _leases = KeepSeededRunLeasedAsync(_stop.Token);
    }

    private async Task KeepSeededRunLeasedAsync(CancellationToken stop)
    {
        var store = Seeded.Factory.Services.GetRequiredService<Kingshot_Utils.Features.GiftCodes.Runs.ClaimRunStore>();
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(20));
        try
        {
            while (await timer.WaitForNextTickAsync(stop))
                await store.ExtendLeaseAsync(Seeded.ClaimRunId, stop);
        }
        catch (OperationCanceledException)
        {
            // the site is shutting down
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _leases;
        _stop.Dispose();
        if (Seeded is not null)
            await Seeded.DisposeAsync();
    }

    /// <summary>Ports this process has handed to a site already: sites boot side by side, and two must not get the same port.</summary>
    private static readonly HashSet<int> Taken = [];

    /// <summary>
    /// A port nothing is listening on right now; the site takes it a moment later. A port this process has already handed out is
    /// never handed out again, so another site's boot in that moment cannot be given the same one.
    /// </summary>
    private static int FreeLoopbackPort()
    {
        while (true)
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port;
            try
            {
                port = ((IPEndPoint)probe.LocalEndpoint).Port;
            }
            finally
            {
                probe.Stop();
            }

            lock (Taken)
            {
                if (Taken.Add(port))
                    return port;
            }
        }
    }
}

