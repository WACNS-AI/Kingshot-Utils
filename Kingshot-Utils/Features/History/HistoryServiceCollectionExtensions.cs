using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.History;

public static class HistoryServiceCollectionExtensions
{
    public static IServiceCollection AddHistory(this IServiceCollection services)
    {
        services.AddSingleton<HistoryStore>();
        services.AddSingleton<WatchlistStore>();
        services.AddSingleton<SnapshotJob>();
        services.AddSingleton<HistoryService>();
        services.AddHostedService(sp => sp.GetRequiredService<SnapshotJob>());
        return services;
    }
}
