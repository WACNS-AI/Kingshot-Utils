using Kingshot_Utils.Data;

namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// <c>GET /healthz</c>: the running commit and whether the database answers. Exposes nothing else, so the deploy check
/// and uptime pings can call it anonymously. Not in the request log, not rate limited, open even behind sign-in.
/// </summary>
public static class HealthEndpoint
{
    public const string Path = "/healthz";

    internal static readonly TimeSpan DbLimit = TimeSpan.FromSeconds(3);

    /// <summary>
    /// The first 7 characters of <c>APP_COMMIT</c>, or "unknown". The deploy sets it to the commit it deployed
    /// (deploy/oracle/compose.yml); without that, the image's own value applies (the Dockerfile's GIT_SHA build arg).
    /// </summary>
    public static string Commit(IConfiguration config)
    {
        var value = config["APP_COMMIT"]?.Trim();
        return string.IsNullOrEmpty(value) ? "unknown" : value[..Math.Min(7, value.Length)];
    }

    /// <summary>True for <c>/healthz</c> in any letter case, with or without one trailing slash (the query string is not part of the path).</summary>
    public static bool IsHealthPath(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        var span = path.AsSpan();
        if (span.Length > 1 && span[^1] == '/')
            span = span[..^1];
        return span.Equals(Path, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Answers health requests at the very front of the pipeline, right after the real client IP is known: before the
    /// request log, the IP block list, localization and authorization, which all read settings from the database. A
    /// hanging database would otherwise hold the probe in those reads (120 s command timeout) before its own 3 s check.
    /// </summary>
    public static IApplicationBuilder UseHealthz(this IApplicationBuilder app) =>
        app.MapWhen(context => IsHealthPath(context.Request.Path.Value), branch => branch.Run(AnswerAsync));

    private static async Task AnswerAsync(HttpContext context)
    {
        var response = context.Response;
        response.Headers.CacheControl = "no-store";
        response.Headers.XContentTypeOptions = "nosniff";
        if (!HttpMethods.IsGet(context.Request.Method))
        {
            response.Headers.Allow = "GET";
            response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        var commit = Commit(context.RequestServices.GetRequiredService<IConfiguration>());
        var db = context.RequestServices.GetRequiredService<IMySqlDb>();
        var ok = false;
        // The limit runs on the site's clock, so a test can fire it by advancing a fake one instead of waiting.
        var time = context.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        using var timeout = new CancellationTokenSource(DbLimit, time);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted, timeout.Token);
        try
        {
            ok = await db.ExecuteScalarAsync<int>("SELECT 1", ct: limit.Token) == 1;
        }
        catch
        {
            if (context.RequestAborted.IsCancellationRequested)
                return; // the caller went away; nobody reads an answer
        }

        response.StatusCode = ok ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
        await response.WriteAsJsonAsync(new { commit, db = ok ? "ok" : "down" }, context.RequestAborted);
    }
}
