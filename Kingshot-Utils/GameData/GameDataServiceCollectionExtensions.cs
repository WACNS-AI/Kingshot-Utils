using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.GameData;

public static class GameDataServiceCollectionExtensions
{
    /// <summary>The game-data tables: store, cached reader, the first-start seeder and the Advisor's and the game-art seed sources, and the game-art resolver.</summary>
    public static IServiceCollection AddGameData(this IServiceCollection services)
    {
        services.AddSingleton<GameDataStore>();
        services.AddSingleton<GameDataService>();
        services.AddSingleton<GameDataEditor>();
        services.AddSingleton<IGameData>(sp => sp.GetRequiredService<GameDataService>());
        services.AddSingleton<IDomainEventHandler<GameTableChanged>>(sp => sp.GetRequiredService<GameDataService>());
        services.AddSingleton<IGameTableSeedSource, AdvisorGameTableSeeds>();
        services.AddSingleton<IGameTableSeedSource, GameArtTableSeeds>();
        services.AddSingleton<IGameTableSeedSource, OfficeGameTableSeeds>();
        services.AddSingleton<IGameArt, GameArtService>();
        services.AddHostedService<GameDataSeeder>();
        return services;
    }
}
