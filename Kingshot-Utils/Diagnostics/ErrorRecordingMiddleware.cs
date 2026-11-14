namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// Records an unhandled exception in <see cref="ErrorLog"/> under the request's trace id, then rethrows it so the error
/// page (Production) or the developer page (Development) still renders. It sits just inside the exception handler:
/// outside it, the handler would swallow the exception before this could see it.
/// </summary>
public sealed class ErrorRecordingMiddleware(RequestDelegate next, ErrorLog errors)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !context.RequestAborted.IsCancellationRequested)
        {
            await errors.RecordAsync(ex, TraceRef.Current(context), "request", context, CancellationToken.None);
            throw;
        }
    }
}
