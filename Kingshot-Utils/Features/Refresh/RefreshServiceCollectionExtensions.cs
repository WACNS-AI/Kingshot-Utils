using Kingshot_Utils.MightPulse.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Refresh;

public static class RefreshServiceCollectionExtensions
{
    public static IServiceCollection AddRefresh(this IServiceCollection services)
    {
        services.AddScoped<RefreshService>();
        return services;
    }
}
