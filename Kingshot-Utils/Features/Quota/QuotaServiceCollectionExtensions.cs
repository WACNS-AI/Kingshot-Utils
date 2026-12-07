using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Quota;

public static class QuotaServiceCollectionExtensions
{
    /// <summary>
    /// Registers the planner, its inputs and the daily record job. Every class in this assembly that implements <see cref="IQuotaConsumer"/>
    /// (and has a parameterless constructor) is registered as a consumer, so a feature adds its consumer by writing the class, nothing central.
    /// </summary>
    public static IServiceCollection AddQuota(this IServiceCollection services)
    {
        foreach (var type in ConsumerTypes())
            services.AddSingleton(typeof(IQuotaConsumer), type);
        services.AddSingleton<QuotaFactsService>();
        services.AddSingleton<QuotaPlanStore>();
        services.AddSingleton<IQuotaPlanner, QuotaPlanner>();
        services.AddSingleton<IQuotaGate, QuotaGate>();
        services.AddSingleton<QuotaPlanJob>();
        services.AddHostedService(sp => sp.GetRequiredService<QuotaPlanJob>());
        return services;
    }

    public static IEnumerable<Type> ConsumerTypes() =>
        typeof(QuotaServiceCollectionExtensions)
            .Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false, IsInterface: false } && typeof(IQuotaConsumer).IsAssignableFrom(t) && t.GetConstructor(Type.EmptyTypes) is not null)
            .OrderBy(t => t.FullName, StringComparer.Ordinal);
}
