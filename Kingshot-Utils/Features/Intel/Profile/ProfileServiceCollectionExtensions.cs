namespace Kingshot_Utils.Features.Intel.Profile;

public static class ProfileServiceCollectionExtensions
{
    /// <summary>The player profile's extras (spec S4-d): verdicts, lineup, badges, chart and feed. Reads stored data only, so it registers no quota consumer.</summary>
    public static IServiceCollection AddProfile(this IServiceCollection services)
    {
        services.AddScoped<ProfileExtrasService>();
        return services;
    }
}
