using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Runs and waits for the background API key usage check of a test site.</summary>
public static class UsageCheckTestSupport
{
    /// <summary>Starts a check unless one runs, then waits until none is running.</summary>
    public static async Task CheckedAsync(SiteFactory f)
    {
        var usage = f.Services.GetRequiredService<ApiKeyUsageService>();
        usage.StartCheck();
        await WaitIdleAsync(usage);
    }

    public static async Task WaitIdleAsync(ApiKeyUsageService usage, TimeSpan? timeout = null)
    {
        var until = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(5));
        while (usage.Checking && DateTime.UtcNow < until)
            await Task.Delay(10);
        if (usage.Checking)
            throw new TimeoutException("The usage check did not finish in time.");
    }

    /// <summary>Answers every plan question with the same result.</summary>
    public sealed class FixedApiKeyTester(MightPulseStatus status, bool? mighty) : IApiKeyTester
    {
        public Task<ApiKeyCheck> TestAsync(string key, CancellationToken ct = default) =>
            Task.FromResult(new ApiKeyCheck(status, mighty));
    }
}
