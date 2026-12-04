using Microsoft.Extensions.DependencyInjection;

using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Kingdoms;
using Kingshot_Utils.Features.Players;

namespace Kingshot_Utils.Features.Scout;

public static class ScoutServiceCollectionExtensions
{
    /// <summary>Registers the scout lookup services: the hub builder, players, alliances and kingdoms.</summary>
    public static IServiceCollection AddScout(this IServiceCollection services)
    {
        services.AddScoped<ScoutHubBuilder>();
        services.AddScoped<PlayerService>();
        services.AddScoped<AllianceService>();
        services.AddScoped<KingdomService>();
        return services;
    }
}
