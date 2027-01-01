using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.Transfers;

public static class TransfersServiceCollectionExtensions
{
    /// <summary>The transfers feed (kingdom feeds spec §4): the store, the job, the pages' service, the admin panel and the opt-out delete. The quota consumers are found by <c>AddQuota</c>.</summary>
    public static IServiceCollection AddTransfers(this IServiceCollection services)
    {
        services.AddSingleton<TransferStore>();
        services.AddSingleton<TransferKingdoms>();
        services.AddSingleton<TransferFeedReader>();
        services.AddScoped<TransferService>();
        services.AddSingleton<Feeds.IFeedPanel, TransferFeedPanel>();
        services.AddSingleton<TransferFeedJob>();
        services.AddHostedService(sp => sp.GetRequiredService<TransferFeedJob>());
        services.AddSingleton<IDomainEventHandler<PlayerOptedOut>, TransferOptOutHandler>();
        return services;
    }
}
