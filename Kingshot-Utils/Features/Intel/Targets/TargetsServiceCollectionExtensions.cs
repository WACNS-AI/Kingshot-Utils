using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.Intel.Changes;

namespace Kingshot_Utils.Features.Intel.Targets;

public static class TargetsServiceCollectionExtensions
{
    /// <summary>
    /// My targets (spec S4-h). The store, the rate gate, the coverage cache and the stats are singletons (the snapshot job and the quota planner use them);
    /// the services that read the signed-in user are scoped. The quota consumer is found by <c>AddQuota</c>; the opt-out handler is <c>IntelOptOutHandler</c>.
    /// </summary>
    public static IServiceCollection AddTargets(this IServiceCollection services)
    {
        services.AddSingleton<TargetStore>();
        services.AddSingleton<TargetRateGate>();
        services.AddSingleton<TargetCoverage>();
        services.AddSingleton<ITargetStats, TargetStats>();
        services.AddSingleton<TargetsPrivacyStore>();
        // Target alerts (S4-k): one singleton matcher answers the change events and keeps its tracked set fresh on add and remove.
        services.AddSingleton<TargetAlertStore>();
        services.AddSingleton<TargetAlertMatcher>();
        services.AddSingleton<IDomainEventHandler<ChangeEventRecorded>>(sp => sp.GetRequiredService<TargetAlertMatcher>());
        services.AddSingleton<IDomainEventHandler<TargetAdded>>(sp => sp.GetRequiredService<TargetAlertMatcher>());
        services.AddSingleton<IDomainEventHandler<TargetRemoved>>(sp => sp.GetRequiredService<TargetAlertMatcher>());
        services.AddScoped<TargetSummaries>();
        services.AddScoped<MyTargets>();
        services.AddScoped<IMyTargets>(sp => sp.GetRequiredService<MyTargets>());
        services.AddScoped<TargetsService>();
        return services;
    }
}
