using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Advisor;

public static class AdvisorServiceCollectionExtensions
{
    public static IServiceCollection AddAdvisor(this IServiceCollection services)
    {
        services.AddSingleton<AdvisorAccountStore>();
        return services;
    }
}
