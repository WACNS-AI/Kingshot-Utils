using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Home;

public static class HomeServiceCollectionExtensions
{
    public static IServiceCollection AddHome(this IServiceCollection services)
    {
        services.AddScoped<HomeService>();
        services.AddScoped<HomeClaimService>();
        services.AddScoped<HomeFeedService>();
        services.AddScoped<MyCommandService>();
        services.AddScoped<IMyCommand>(sp => sp.GetRequiredService<MyCommandService>());
        return services;
    }
}
