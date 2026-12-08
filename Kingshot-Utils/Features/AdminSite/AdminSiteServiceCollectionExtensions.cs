using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.SitePages;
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
        // The Needs you queue: the service is a singleton (it caches); each source reads its own table or setting.
        services.AddSingleton<AdminQueueSnoozeStore>();
        services.AddSingleton<INeedsYouService, NeedsYouService>();
        services.AddSingleton<INeedsYouSource, ClaimsQueueSource>();
        services.AddSingleton<INeedsYouSource, PrivacyQueueSource>();
        services.AddSingleton<INeedsYouSource, CodesQueueSource>();
        services.AddSingleton<INeedsYouSource, SourcesQueueSource>();
        services.AddSingleton<INeedsYouSource, RedeemQueueSource>();
        services.AddSingleton<INeedsYouSource, ReviewQueueSource>();
        services.AddScoped<IDomainEventHandler<RemovalRequested>, QueueInvalidation>();
        services.AddScoped<IDomainEventHandler<GiftCodePublished>, QueueInvalidation>();
        services.AddScoped<IDomainEventHandler<Kingshot_Utils.Features.Verification.ClaimFiled>, QueueInvalidation>();
        services.AddScoped<IDomainEventHandler<Kingshot_Utils.Features.Verification.VerificationNeedsReview>, QueueInvalidation>();
        services.AddScoped<IDomainEventHandler<Kingshot_Utils.Features.Verification.VerificationAttemptPassed>, QueueInvalidation>();
        services.AddScoped<IDomainEventHandler<Kingshot_Utils.Features.Verification.VerificationAttemptFailed>, QueueInvalidation>();
        services.AddSingleton<BannedUserStore>();
        services.AddSingleton<Kingshot_Utils.Admin.BackupGate>();
        services.AddSingleton<Kingshot_Utils.Admin.IBackupExport, Kingshot_Utils.Admin.MySqlBackupExport>();
        return services;
    }
}
