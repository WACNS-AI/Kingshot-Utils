namespace Kingshot_Utils.Features.AllianceAccents;

public static class AllianceAccentsServiceCollectionExtensions
{
    public static IServiceCollection AddAllianceAccents(this IServiceCollection services)
    {
        services.AddSingleton<AllianceAccentStore>();
        return services;
    }
}
