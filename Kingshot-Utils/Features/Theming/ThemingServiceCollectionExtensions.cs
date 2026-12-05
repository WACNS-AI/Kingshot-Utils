using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Theming;

public static class ThemingServiceCollectionExtensions
{
    public static IServiceCollection AddTheming(this IServiceCollection services)
    {
        services.AddSingleton<IUserPreferenceStore, UserPreferenceStore>();
        services.AddSingleton<IThemeResolver, ThemeResolver>();
        return services;
    }
}
