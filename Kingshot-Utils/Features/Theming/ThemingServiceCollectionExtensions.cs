using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Theming;

public static class ThemingServiceCollectionExtensions
{
    public static IServiceCollection AddTheming(this IServiceCollection services)
    {
        services.AddSingleton<IThemeResolver, DefaultThemeResolver>();
        return services;
    }
}
