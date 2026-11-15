using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;

namespace Kingshot_Utils.Models;

public class ErrorViewModel
{
    public string? RequestId { get; set; }

    public bool ShowRequestId => !string.IsNullOrEmpty(RequestId);

    /// <summary>The local path and query of the page that failed, offered as "Try again"; null when retrying makes no sense.</summary>
    public string? RetryPath { get; set; }

    /// <summary>
    /// Builds the model for the error page: the trace reference, plus a retry link to the original page when the failed
    /// request was a GET to a local path (a POST would resubmit a form; an off-site path would be an open redirect).
    /// </summary>
    public static ErrorViewModel For(HttpContext context)
    {
        string? path = null;
        string? query = null;
        if (context.Features.Get<IExceptionHandlerPathFeature>() is { } failed)
        {
            path = failed.Path;
            query = context.Request.QueryString.Value; // the exception handler keeps the original query string
        }
        else if (context.Features.Get<IStatusCodeReExecuteFeature>() is { } reExecuted)
        {
            path = reExecuted.OriginalPathBase + reExecuted.OriginalPath;
            query = reExecuted.OriginalQueryString;
        }

        return new ErrorViewModel
        {
            RequestId = Diagnostics.TraceRef.Current(context),
            RetryPath = path is null ? null : SafeRetryPath(context.Request.Method, path, query),
        };
    }

    /// <summary>The retry target, or null unless the method is GET and the path is local (starts with one "/").</summary>
    public static string? SafeRetryPath(string method, string? path, string? query)
    {
        if (!HttpMethods.IsGet(method) || string.IsNullOrEmpty(path))
            return null;
        if (path[0] != '/' || (path.Length > 1 && (path[1] == '/' || path[1] == '\\')))
            return null;
        return path + (query ?? "");
    }
}
