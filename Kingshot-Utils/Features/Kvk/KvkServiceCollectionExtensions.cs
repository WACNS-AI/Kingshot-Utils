using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Kvk;

public static class KvkServiceCollectionExtensions
{
    public static IServiceCollection AddKvk(this IServiceCollection services)
    {
        services.AddScoped<KvkService>();
        services.AddSingleton<KvkMatchupIndex>();
        return services;
    }
}
