namespace Kingshot_Utils.Security;

/// <summary>
/// Whether a request reached the site through a trusted proxy (a tunnel or reverse proxy publishing it), rather than
/// from a browser on the machine itself. The forwarded-headers middleware leaves <c>X-Original-For</c> when it applied
/// a trusted proxy's <c>X-Forwarded-For</c>; a client-sent copy of that header is removed before it runs (Program.cs).
/// A Development instance published this way keeps its developer conveniences for localhost only.
/// </summary>
public static class ProxiedRequest
{
    public const string MarkerHeader = "X-Original-For";

    public static bool Is(HttpContext context) => context.Request.Headers.ContainsKey(MarkerHeader);
}
