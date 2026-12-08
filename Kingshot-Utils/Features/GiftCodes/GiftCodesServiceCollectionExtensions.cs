using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.GiftCodes.Runs;
using Kingshot_Utils.Features.GiftCodes.Sources;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>
/// Registers the gift-code feature. Split in three so each part runs where it did in <c>Program.cs</c>: hosted services start
/// in registration order, and other areas' workers sit between these.
/// </summary>
public static class GiftCodesServiceCollectionExtensions
{
    /// <summary>Sources, the code store, the check job and the redeem services.</summary>
    public static IServiceCollection AddGiftCodes(this IServiceCollection services)
    {
        // Gift codes: sources read through one fetcher (robots.txt, User-Agent, limits), checked on the owner's schedule.
        services
            .AddHttpClient(GiftCodeFetcher.ClientName)
            .ConfigurePrimaryHttpMessageHandler(FetcherHandler);
        services.AddSingleton<IGiftCodeParser, KingshotNetParser>();
        services.AddSingleton<IGiftCodeParser, SectionListParser>();
        services.AddSingleton<IGiftCodeParser, KingshotOptimizerParser>();
        services.AddSingleton<IGiftCodeParser, KingshotNetApiParser>();
        services.AddSingleton<GiftCodeParsers>();
        services.AddSingleton<GiftCodeFetcher>();
        services.AddSingleton<GiftCodeStore>();
        services.AddSingleton<CodesBadge>();
        services.AddSingleton<GiftCodeSourceStore>();
        services.AddSingleton<GiftCodeCheckService>();
        services.AddSingleton<GiftCodeJob>();
        services.AddHostedService(sp => sp.GetRequiredService<GiftCodeJob>());

        // Gift-code auto-redeem: isolated and best-effort; a broken game service only fills the queue's results.
        services.AddHttpClient(CenturyGamesRedeemer.ClientName);
        services.AddSingleton<IGiftCodeRedeemer, CenturyGamesRedeemer>();
        services.AddSingleton<IRedeemPacer, RedeemPacer>();
        services.AddSingleton<IRedeemExits, RedeemExits>();
        services.AddSingleton<IRedeemProxyChecker, RedeemProxyChecker>();
        services.AddSingleton<RedeemProxyList>();
        services.AddSingleton<RedeemProxyTasks>();
        services.AddSingleton<RedeemProxySources>();
        services
            // The owner's download wait (up to 120 s) is the only deadline, not HttpClient's default 100 s.
            .AddHttpClient(RedeemProxySources.ClientName, c => c.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(RedeemProxySources.PublicOnlyHandler);
        services.AddSingleton<GiftRedeemService>();
        services.AddSingleton<GiftCodePlayers>();
        services.AddSingleton<GiftReceiptSeenStore>();
        // The gift-codes page: its card (shared with Home) and the planner that builds the whole page.
        services.AddScoped<IGiftCardBuilder, GiftCardBuilder>();
        services.AddScoped<GiftCodePagePlanner>();
        return services;
    }

    /// <summary>
    /// The handler for the gift-code fetcher: the same public-address-only connect check as the proxy-list download (an owner-added
    /// source address must never reach loopback, private or link-local hosts), with redirects left to the fetcher.
    /// </summary>
    public static SocketsHttpHandler FetcherHandler()
    {
        var handler = RedeemProxySources.PublicOnlyHandler();
        handler.AllowAutoRedirect = false;
        return handler;
    }

    /// <summary>The publish handler and the redeem, expiry and roster workers.</summary>
    public static IServiceCollection AddGiftCodeWorkers(this IServiceCollection services)
    {
        services.AddScoped<IDomainEventHandler<GiftCodePublished>, QueueOnGiftCodePublished>();
        services.AddSingleton<GiftCodeRedeemJob>();
        services.AddHostedService(sp => sp.GetRequiredService<GiftCodeRedeemJob>());
        services.AddSingleton<GiftCodeExpiryCheck>();
        services.AddSingleton<GiftCodeExpiryJob>();
        services.AddHostedService(sp => sp.GetRequiredService<GiftCodeExpiryJob>());
        services.AddSingleton<GiftCodeRosterSync>();
        services.AddHostedService(sp => sp.GetRequiredService<GiftCodeRosterSync>());
        return services;
    }

    /// <summary>Claim runs: the store and the worker that works through a run.</summary>
    public static IServiceCollection AddClaimRuns(this IServiceCollection services)
    {
        services.AddSingleton<ClaimRunStore>();
        services.AddSingleton<ClaimRunWorker>();
        services.AddHostedService(sp => sp.GetRequiredService<ClaimRunWorker>());
        return services;
    }
}
