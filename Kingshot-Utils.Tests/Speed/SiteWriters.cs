using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Traffic;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>
/// The site's batch writers. Each holds rows in memory and writes them on a real-time timer (every 2 s, or 10 s for
/// <see cref="ResourceViews"/>), and <c>Jobs:Enabled=false</c> does not stop them. A timer tick that lands inside a
/// measured window would add its commands at random, so the speed tests flush every writer at fixed points instead: the
/// rows a request writes then land in that request's window, and nothing from a timer lands at a random moment.
/// </summary>
internal static class SiteWriters
{
    public static async Task FlushAsync(SpeedSite env)
    {
        var services = env.Site.Factory.Services;
        await services.GetRequiredService<RequestLogWriter>().FlushAsync();
        await services.GetRequiredService<SiteRequestLog>().FlushAsync();
        await services.GetRequiredService<ApiCallLog>().FlushAsync();
        await services.GetRequiredService<DbLogWriter>().FlushAsync();
        await services.GetRequiredService<ResourceViews>().FlushAsync();
    }
}
