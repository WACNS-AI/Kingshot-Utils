using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Sources;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>A site with a routable fake web, a controllable clock and a record of published codes.</summary>
public sealed class GiftCodeEnv : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);

    public const string KingshotNet = "https://kingshot.net/gift-codes";
    public const string PocketGamer = "https://www.pocketgamer.com/kingshot/codes/";
    public const string Beebom = "https://beebom.com/kingshot-codes/";
    public const string KingshotOptimizer = "https://kingshotoptimizer.com/gift-codes/";
    public const string KingshotNetApi = "https://kingshot.net/api/gift-codes";

    public RoutingHttpHandler Web { get; } = new();
    public FakeTimeProvider Clock { get; } = new(T0);
    public List<GiftCodePublished> Published { get; } = [];
    public SiteFactory Site { get; }

    public GiftCodeEnv()
    {
        // Jobs off: FakeTimeProvider.Advance would wake the hosted jobs mid-test. Job tests build the job themselves.
        Site = new SiteFactory()
            .WithConfig("Jobs:Enabled", "false")
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<TimeProvider>(Clock);
                s.AddHttpClient(GiftCodeFetcher.ClientName).ConfigurePrimaryHttpMessageHandler(() => Web);
                s.AddScoped<IDomainEventHandler<GiftCodePublished>>(_ => new Recorder(Published));
            });
        _ = Site.Server; // boot (migrations)
    }

    public T Get<T>()
        where T : notnull => Site.Services.GetRequiredService<T>();

    public GiftCodeStore Codes => Get<GiftCodeStore>();
    public GiftCodeSourceStore Sources => Get<GiftCodeSourceStore>();
    public GiftCodeCheckService Checks => Get<GiftCodeCheckService>();
    public IMySqlDb Db => Get<IMySqlDb>();

    /// <summary>A job on this site's services that always leads (the hosted one is off).</summary>
    public GiftCodeJob NewJob(Kingshot_Utils.Jobs.JobStatus? status = null) => new(Checks, Get<ISiteSettingsService>(), Clock, jobStatus: status);

    public async Task Configure(Func<SiteSettings, SiteSettings> change)
    {
        var settings = Get<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    /// <summary>Serves the default sources from the saved fixtures.</summary>
    public GiftCodeEnv ServeDefaults()
    {
        Web.On(KingshotNet, System.Net.HttpStatusCode.OK, RoutingHttpHandler.Fixture("giftcodes_kingshotnet.html"));
        Web.On(PocketGamer, System.Net.HttpStatusCode.OK, RoutingHttpHandler.Fixture("giftcodes_pocketgamer.html"));
        Web.On(Beebom, System.Net.HttpStatusCode.OK, RoutingHttpHandler.Fixture("giftcodes_beebom.html"));
        Web.On(KingshotOptimizer, System.Net.HttpStatusCode.OK, RoutingHttpHandler.Fixture("giftcodes_kingshotoptimizer.html"));
        Web.On(KingshotNetApi, System.Net.HttpStatusCode.OK, RoutingHttpHandler.Fixture("giftcodes_kingshotnet_api.json"), "application/json");
        return this;
    }

    public async Task<GiftCodeSource> SourceAsync(string url) => (await Sources.AllAsync()).Single(s => s.Url == url);

    public void Dispose() => Site.Dispose();

    private sealed class Recorder(List<GiftCodePublished> into) : IDomainEventHandler<GiftCodePublished>
    {
        public Task HandleAsync(GiftCodePublished e, CancellationToken ct)
        {
            lock (into)
                into.Add(e);
            return Task.CompletedTask;
        }
    }
}
