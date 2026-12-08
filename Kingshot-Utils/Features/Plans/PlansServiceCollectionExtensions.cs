using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Plans;

public static class PlansServiceCollectionExtensions
{
    public static IServiceCollection AddPlans(this IServiceCollection services)
    {
        services.AddSingleton<PlanRateSnapshot>();
        services.AddSingleton<PlanService>();
        return services;
    }
}
