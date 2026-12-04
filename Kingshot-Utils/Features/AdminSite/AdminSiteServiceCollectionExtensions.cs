using Kingshot_Utils.Features.Admin;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.AdminSite;

public static class AdminSiteServiceCollectionExtensions
{
    public static IServiceCollection AddAdminSite(this IServiceCollection services)
    {
        services.AddScoped<AdminStatusService>();
        services.AddScoped<AdminOverviewStore>();
        services.AddScoped<AdminOverviewService>();
        services.AddScoped<JobControl>();
        services.AddSingleton<BannedUserStore>();
        return services;
    }
}
