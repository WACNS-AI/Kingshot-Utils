using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.GameData;

public static class GameDataServiceCollectionExtensions
{
    /// <summary>The game-data tables: store, cached reader, the first-start seeder and the Advisor's seed source. DC-9 adds its own <see cref="IGameTableSeedSource"/>.</summary>
    public static IServiceCollection AddGameData(this IServiceCollection services)
    {
        services.AddSingleton<GameDataStore>();
        services.AddSingleton<GameDataService>();
        services.AddSingleton<GameDataEditor>();
        services.AddSingleton<IGameData>(sp => sp.GetRequiredService<GameDataService>());
        services.AddSingleton<IDomainEventHandler<GameTableChanged>>(sp => sp.GetRequiredService<GameDataService>());
        services.AddSingleton<IGameTableSeedSource, AdvisorGameTableSeeds>();
        services.AddHostedService<GameDataSeeder>();
        return services;
    }
}
