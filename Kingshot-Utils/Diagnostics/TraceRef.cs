using System.Diagnostics;

namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// The one correlation id of a request: the W3C trace id (32 hex characters) of the current activity. It is the
/// reference the error page shows, and the key of error, log, request and audit rows. Without an activity (nothing is
/// listening), one random id is made per request and kept in <see cref="HttpContext.Items"/>, so every reader agrees.
/// </summary>
public static class TraceRef
{
    private const string ItemKey = "diagnostics.trace-id";

    public static string Current(HttpContext context)
    {
        if (Activity.Current is { } activity && activity.TraceId != default)
            return activity.TraceId.ToHexString();
        if (context.Items[ItemKey] is string kept)
            return kept;
        var made = ActivityTraceId.CreateRandom().ToHexString();
        context.Items[ItemKey] = made;
        return made;
    }

    /// <summary>The current activity's trace id outside a request (background work), or null.</summary>
    public static string? Ambient() => Activity.Current is { } a && a.TraceId != default ? a.TraceId.ToHexString() : null;
}
