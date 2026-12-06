using Kingshot_Utils.Localization;
using Microsoft.Net.Http.Headers;

namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// How long a request may run before the site gives up on it. The seconds come from Admin → Settings. A deadline is
/// cooperative: it cancels the request's token and the answer is given once the work has stopped, so work that ignores
/// cancellation runs to its end (see <see cref="RequestDeadlineMiddleware"/>).
/// </summary>
public enum DeadlineKind
{
    /// <summary>A visitor page or call (the default outside <c>/admin</c>).</summary>
    Public,

    /// <summary>An owner page (the default under <c>/admin</c>).</summary>
    Admin,

    /// <summary>A known slow owner action: a backup, an import, a data reset.</summary>
    Long,

    /// <summary>No deadline.</summary>
    None,
}

/// <summary>Puts an action or controller on a deadline other than the one its path would give it.</summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequestDeadlineAttribute(DeadlineKind kind) : Attribute
{
    public DeadlineKind Kind { get; } = kind;
}

/// <summary>
/// Gives every routed request a deadline. <see cref="HttpContext.RequestAborted"/> is replaced for the rest of the
/// pipeline by a token that also fires at the deadline, so database calls, API calls and anything else that honours the
/// token stop. A request that is still unanswered at that point gets a 503 (the branded page for a browser, a small JSON
/// body for a fetch call); one that has already started its response is cut. A visitor who simply went away is not a
/// deadline and is left alone. Sits right after routing, so <c>/healthz</c> (answered earlier) has none.
/// <para>
/// The deadline is cooperative on purpose. It cancels a token; it does not abandon the request. The 503 is written only
/// after the downstream work has stopped, because an action left running would keep using an <see cref="HttpContext"/>
/// the server recycles for the next request. Work that ignores cancellation (a synchronous export, an action that passes
/// <see cref="CancellationToken.None"/> so it is never half done) is therefore not cut short and finishes with its own
/// response. Such an action that must never be interrupted is marked <see cref="DeadlineKind.None"/>.
/// </para>
/// </summary>
public sealed class RequestDeadlineMiddleware(RequestDelegate next, SafeSiteSettings settings, TimeProvider time)
{
    public const int RetryAfterSeconds = 5;

    private const string TimeoutJson = """{"error":"timeout"}""";

    public async Task InvokeAsync(HttpContext context)
    {
        var kind = context.GetEndpoint() is { } endpoint ? KindFor(context, endpoint) : DeadlineKind.None;
        if (kind == DeadlineKind.None)
        {
            await next(context);
            return;
        }

        var original = context.RequestAborted;
        var s = await settings.GetAsync(original);
        var seconds = kind switch
        {
            DeadlineKind.Admin => s.RequestDeadlineAdminSeconds,
            DeadlineKind.Long => s.RequestDeadlineLongSeconds,
            _ => s.RequestDeadlinePublicSeconds,
        };

        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(seconds), time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(original, deadline.Token);
        context.RequestAborted = linked.Token;
        try
        {
            await next(context);
        }
        catch (Exception ex) when (
            (ex is OperationCanceledException || ex.InnerException is OperationCanceledException)
            && deadline.IsCancellationRequested
            && !original.IsCancellationRequested
        )
        {
            await GiveUpAsync(context, kind, seconds);
        }
        finally
        {
            context.RequestAborted = original;
        }
    }

    private static DeadlineKind KindFor(HttpContext context, Endpoint endpoint) =>
        endpoint.Metadata.GetMetadata<RequestDeadlineAttribute>()?.Kind
        ?? (context.Request.Path.StartsWithSegments("/admin") ? DeadlineKind.Admin : DeadlineKind.Public);

    private static async Task GiveUpAsync(HttpContext context, DeadlineKind kind, int seconds)
    {
        var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger<RequestDeadlineMiddleware>();
        var response = context.Response;
        if (response.HasStarted)
        {
            // Too late for a clean answer; cutting the connection tells the browser the page is incomplete.
            logger.LogInformation(
                "{Method} {Path} passed its {Seconds}s {Kind} deadline after the response had started; connection aborted",
                context.Request.Method,
                SensitivePaths.Redact(context.Request.Path.Value),
                seconds,
                kind
            );
            context.Abort();
            return;
        }

        logger.LogWarning(
            "{Method} {Path} passed its {Seconds}s {Kind} deadline; answered 503",
            context.Request.Method,
            SensitivePaths.Redact(context.Request.Path.Value),
            seconds,
            kind
        );
        foreach (var header in new[]
        {
            HeaderNames.SetCookie,
            HeaderNames.Location,
            HeaderNames.ETag,
            HeaderNames.LastModified,
            HeaderNames.ContentDisposition,
            HeaderNames.ContentRange,
            HeaderNames.AcceptRanges,
            HeaderNames.ContentEncoding,
        })
            response.Headers.Remove(header);
        response.ContentType = null;
        response.ContentLength = null;
        response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        response.Headers.RetryAfter = RetryAfterSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
        response.Headers.CacheControl = "no-store";

        // A page leaves the body empty so the status-code pages render /status/503 in the site layout.
        if (!context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase))
        {
            response.ContentType = "application/json; charset=utf-8";
            await response.WriteAsync(TimeoutJson, CancellationToken.None);
        }
    }
}
