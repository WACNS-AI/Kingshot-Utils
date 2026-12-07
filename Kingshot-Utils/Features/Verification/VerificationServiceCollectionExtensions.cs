using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Features.Verification;

public static class VerificationServiceCollectionExtensions
{
    /// <summary>
    /// Faster verification (rename-code): the attempt store, the service and the sweep that deletes expired attempts and pictures. The quota
    /// consumer is found by <c>AddQuota</c> (it scans the assembly); the queue source and its cache handlers are registered by <c>AddAdminSite</c>.
    /// </summary>
    public static IServiceCollection AddVerification(this IServiceCollection services)
    {
        services.AddSingleton<VerificationAttemptStore>();
        services.AddSingleton<IVerificationService, VerificationService>();
        services.AddSingleton<VerificationAttemptSweep>();
        services.AddHostedService(sp => sp.GetRequiredService<VerificationAttemptSweep>());
        return services;
    }
}
