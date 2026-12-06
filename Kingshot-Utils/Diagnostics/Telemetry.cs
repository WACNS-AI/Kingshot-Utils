using System.Diagnostics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// Tracing for the site: spans for incoming requests, outgoing HTTP (MightPulse), MySqlConnector and the site's own
/// work (<see cref="Source"/>). Traces are always created, so every request and background tick has a trace id for the
/// logs; they leave the process only when <c>OTEL_EXPORTER_OTLP_ENDPOINT</c> is set (OTLP to that collector).
/// </summary>
public static class Telemetry
{
    public const string SourceName = "Kingshot-Utils";
    public static readonly ActivitySource Source = new(SourceName);

    public static IServiceCollection AddSiteTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        var endpoint = configuration["OTEL_EXPORTER_OTLP_ENDPOINT"];
        services
            .AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(SourceName))
            .WithTracing(t =>
            {
                t.AddSource(SourceName).AddSource("MySqlConnector").AddAspNetCoreInstrumentation(o =>
                        o.EnrichWithHttpRequest = (activity, request) =>
                        {
                            // A set-password link carries its token in the path; the span must not.
                            if (SensitivePaths.Redact(request.Path.Value) is { } path && path != request.Path.Value)
                                activity.SetTag("url.path", path);
                        }
                    ).AddHttpClientInstrumentation();
                if (!string.IsNullOrWhiteSpace(endpoint))
                    t.AddOtlpExporter();
            });
        return services;
    }

    /// <summary>
    /// A new root span for one unit of background work (a job tick), so its logs and errors share one trace id that is
    /// not mixed with whatever ran before. Null when nothing listens.
    /// </summary>
    public static Activity? StartRoot(string name)
    {
        var previous = Activity.Current;
        Activity.Current = null;
        var activity = Source.StartActivity(name, ActivityKind.Internal);
        if (activity is null)
            Activity.Current = previous;
        return activity;
    }
}
