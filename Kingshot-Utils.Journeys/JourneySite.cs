using System.Net;
using System.Net.Sockets;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

// CI splits the journeys over parallel machines the same way as the main suite (see TestShards); each shard boots its own site.
[assembly: TestFramework("Kingshot_Utils.Tests.Infrastructure.ShardedTestFramework", "Kingshot-Utils.Tests")]

namespace Kingshot_Utils.Journeys;

/// <summary>
/// One seeded site served on a real local port, because a browser cannot reach an in-memory test server. Shared by every
/// journey in the collection (one site, one browser): booting and seeding take a few seconds.
/// </summary>
public sealed class JourneySite : IAsyncLifetime
{
    private readonly CancellationTokenSource _stop = new();
    private Task _leases = Task.CompletedTask;

    public SeededSite Seeded { get; private set; } = null!;

    /// <summary>The site's address, for example <c>http://127.0.0.1:51234</c>, without a trailing slash.</summary>
    public string BaseUrl { get; private set; } = "";

    public async Task InitializeAsync()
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

    public async Task DisposeAsync()
    {
        await _stop.CancelAsync();
        await _leases;
        _stop.Dispose();
        await Seeded.DisposeAsync();
    }

    /// <summary>A port nothing is listening on right now; the site takes it a moment later.</summary>
    private static int FreeLoopbackPort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        try
        {
            return ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        finally
        {
            probe.Stop();
        }
    }
}

[CollectionDefinition(Name)]
public sealed class JourneyCollection : ICollectionFixture<JourneySite>, ICollectionFixture<Browser>
{
    public const string Name = "Journeys";
}
