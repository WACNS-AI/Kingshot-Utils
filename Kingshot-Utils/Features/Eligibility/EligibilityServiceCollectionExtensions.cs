using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Eligibility;

public static class EligibilityServiceCollectionExtensions
{
    /// <summary>The eligibility rule: rule store (and the events that drop its cache), stored-copy facts and <see cref="IEligibility"/>.</summary>
    public static IServiceCollection AddEligibility(this IServiceCollection services)
    {
        services.AddSingleton<EligibilityRuleStore>();
        services.AddSingleton<IDomainEventHandler<EligibilityRuleChanged>>(sp => sp.GetRequiredService<EligibilityRuleStore>());
        services.AddSingleton<IDomainEventHandler<SiteSettingsChanged>>(sp => sp.GetRequiredService<EligibilityRuleStore>());
        services.AddSingleton<GovernorFactsReader>();
        services.AddSingleton<EligibilityPreview>();
        services.AddSingleton<EligibilityService>();
        services.AddSingleton<IEligibility>(sp => sp.GetRequiredService<EligibilityService>());
        return services;
    }
}
