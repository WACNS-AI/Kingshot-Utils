using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.BearHunt;

public static class BearHuntServiceCollectionExtensions
{
    /// <summary>Bear Hunt tracker: hunts and per-player results, entered or imported by the owner.</summary>
    public static IServiceCollection AddBearHunt(this IServiceCollection services)
    {
        services.AddSingleton<BearHuntStore>();
        services.AddSingleton<BearHuntService>();
        return services;
    }
}
