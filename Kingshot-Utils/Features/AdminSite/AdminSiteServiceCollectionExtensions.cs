using Kingshot_Utils.Features.AdminSite;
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
        services.AddSingleton<Kingshot_Utils.Admin.BackupGate>();
        services.AddSingleton<Kingshot_Utils.Admin.IBackupExport, Kingshot_Utils.Admin.MySqlBackupExport>();
        return services;
    }
}
