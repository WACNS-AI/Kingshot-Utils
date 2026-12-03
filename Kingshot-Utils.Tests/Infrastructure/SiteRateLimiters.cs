using System.Reflection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Finds a site's rate limiters so a disposed test site can dispose them. A partitioned limiter runs a timer loop until it is
/// disposed, and ASP.NET disposes neither the global limiter nor the one its rate-limiting middleware builds for endpoint
/// policies. A real server has one site per process, so nothing is lost there; a test process is left with every site it ever
/// made, each still reachable from its limiter's timer.
/// </summary>
internal static class SiteRateLimiters
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    public static List<IDisposable> Find(IHost host)
    {
        var found = new List<IDisposable>();
        if (host.Services.GetService<IOptions<RateLimiterOptions>>()?.Value.GlobalLimiter is { } global)
            found.Add(global);

        // The middleware's own limiter is a private field of an object only the request pipeline holds, so walk the pipeline.
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        var queue = new Queue<object>();
        if (host.Services.GetService<IServer>() is { } server)
            queue.Enqueue(server);
        while (queue.Count > 0 && seen.Count < 5000)
        {
            var node = queue.Dequeue();
            if (!seen.Add(node))
                continue;
            if (node is Delegate handler)
            {
                foreach (var one in handler.GetInvocationList())
                {
                    if (one.Target is { } target)
                        queue.Enqueue(target);
                }
                continue;
            }

            var isLimiterMiddleware = node.GetType().Name == "RateLimitingMiddleware";
            for (var type = node.GetType(); type is not null && type != typeof(object); type = type.BaseType)
            {
                foreach (var field in type.GetFields(Fields))
                {
                    var value = field.FieldType.IsPrimitive ? null : field.GetValue(node);
                    if (value is null)
                        continue;
                    if (isLimiterMiddleware && value is IDisposable limiter && field.Name.Contains("Limiter", StringComparison.OrdinalIgnoreCase))
                        found.Add(limiter);
                    else if (IsPipelinePart(value))
                        queue.Enqueue(value);
                }
            }
        }

        return found;
    }

    /// <summary>What can lead to the next piece of the pipeline: delegates, their closures, middleware and the server's wrappers.</summary>
    private static bool IsPipelinePart(object value)
    {
        if (value is Delegate)
            return true;
        var name = value.GetType().FullName ?? "";
        return name.Contains("DisplayClass", StringComparison.Ordinal)
            || name.Contains("Middleware", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore.TestHost.", StringComparison.Ordinal)
            || name.StartsWith("Microsoft.AspNetCore.Hosting.HostingApplication", StringComparison.Ordinal);
    }
}
