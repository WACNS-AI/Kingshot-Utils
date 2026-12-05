using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Mood;

public static class MoodServiceCollectionExtensions
{
    public static IServiceCollection AddMood(this IServiceCollection services)
    {
        services.AddSingleton<IMoodSources, StoredMoodSources>();
        services.AddSingleton<SiteMood>();
        return services;
    }
}
