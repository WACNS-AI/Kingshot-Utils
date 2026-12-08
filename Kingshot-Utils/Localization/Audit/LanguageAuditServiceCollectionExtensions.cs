namespace Kingshot_Utils.Localization.Audit;

public static class LanguageAuditServiceCollectionExtensions
{
    /// <summary>The language audit and its sources (resource files, site name, event types). Another feature adds its own <see cref="ILocalizedTextSource"/> with one more registration.</summary>
    public static IServiceCollection AddLanguageAudit(this IServiceCollection services)
    {
        services.AddSingleton<ILocalizedTextSource, ResxTextSource>();
        services.AddSingleton<ILocalizedTextSource, SiteNameTextSource>();
        services.AddSingleton<ILocalizedTextSource, EventTypesTextSource>();
        services.AddSingleton<ILocalizationAudit, LocalizationAudit>();
        return services;
    }
}
