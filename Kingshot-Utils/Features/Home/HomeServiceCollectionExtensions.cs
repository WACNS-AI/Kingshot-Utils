using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Home;

public static class HomeServiceCollectionExtensions
{
    public static IServiceCollection AddHome(this IServiceCollection services)
    {
        services.AddScoped<HomeService>();
        services.AddScoped<HomeClaimService>();
        services.AddScoped<HomeFeedService>();
        services.AddSingleton<IHomeVisits, HomeVisits>();
        services.AddScoped<MyCommandService>();
        services.AddScoped<IMyCommand>(sp => sp.GetRequiredService<MyCommandService>());
        services.AddScoped<BriefingService>();
        services.AddScoped<IBriefingSource, KvkBriefingSource>();
        services.AddScoped<IBriefingSource, LineupBriefingSource>();
        services.AddScoped<IBriefingSource, CodesBriefingSource>();
        services.AddScoped<IBriefingSource, SignupBriefingSource>();
        services.AddScoped<IBriefingSource, EventBriefingSource>();
        services.AddScoped<IBriefingSource, TargetBriefingSource>();
        services.AddScoped<IBriefingSource, VerifyBriefingSource>();
        services.AddScoped<IBriefingAlerts, NoBriefingAlerts>(); // S4's target alerts replace this one
        return services;
    }
}
