using Kingshot_Utils.Data;

namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// <c>GET /healthz</c>: the running commit and whether the database answers. Exposes nothing else, so the deploy check
/// and uptime pings can call it anonymously. Not in the request log, not rate limited, open even behind sign-in.
/// </summary>
public static class HealthEndpoint
{
    public const string Path = "/healthz";

    private static readonly TimeSpan DbLimit = TimeSpan.FromSeconds(3);

    /// <summary>The first 7 characters of <c>APP_COMMIT</c> (set from the image's GIT_SHA build arg), or "unknown".</summary>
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

    public static IEndpointConventionBuilder MapHealthz(this IEndpointRouteBuilder app) =>
        app.MapGet(
                Path,
                async (HttpContext context, IMySqlDb db, IConfiguration config) =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    var commit = Commit(config);
                    var ok = false;
                    using var limit = CancellationTokenSource.CreateLinkedTokenSource(context.RequestAborted);
                    limit.CancelAfter(DbLimit);
                    try
                    {
                        ok = await db.ExecuteScalarAsync<int>("SELECT 1", ct: limit.Token) == 1;
                    }
                    catch
                    {
                        if (context.RequestAborted.IsCancellationRequested)
                            return Results.Empty; // the caller went away; nobody reads an answer
                    }

                    return Results.Json(
                        new { commit, db = ok ? "ok" : "down" },
                        statusCode: ok ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable
                    );
                }
            )
            .AllowAnonymous()
            .DisableRateLimiting();
}
