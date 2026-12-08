using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Kingshot_Utils.Features.Kvk;

public static class KvkServiceCollectionExtensions
{
    public static IServiceCollection AddKvk(this IServiceCollection services)
    {
        services.AddScoped<KvkService>();
        services.AddSingleton<KvkMatchupIndex>();
        services.TryAddSingleton<IKvkDayThemes, NoKvkDayThemes>();
        services.AddScoped<Dossier.KvkDossierService>();
        services.AddSingleton<Dossier.KvkTownCenterReader>();
        services.AddScoped<Dossier.IKvkOpponent, Dossier.KvkOpponentService>();
        return services;
    }
}
