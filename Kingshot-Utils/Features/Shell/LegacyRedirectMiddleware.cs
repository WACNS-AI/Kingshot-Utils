using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.WebUtilities;

namespace Kingshot_Utils.Features.Shell;

/// <summary>
/// Answers an old, moved address with a redirect to the page that replaced it (S3 §4.4, <see cref="LegacyRedirects"/>). It runs before
/// routing, so the old actions are simply no longer reached; only GET and HEAD are looked at (a POST to the same path is untouched).
/// The sign-in wall comes later in the pipeline, so a signed-out visitor goes to the new address first and through the wall from there.
/// Each hit is tagged for the request log (<c>legacy:&lt;old pattern&gt;</c>), so the owner sees in Traffic which old addresses are still used.
/// </summary>
/// <remarks>
/// <c>Navigation:LegacyRedirects</c> (configuration, default on) is an operations switch; the test host turns it off so the tests of the old
/// actions, which S3-c2 deletes together with them, can still reach those actions.
/// </remarks>
public sealed class LegacyRedirectMiddleware(RequestDelegate next, ISettings settings, IConfiguration configuration)
{
    private readonly bool _enabled = configuration.GetValue("Navigation:LegacyRedirects", true);

    public async Task InvokeAsync(HttpContext context)
    {
        var request = context.Request;
        if (!_enabled || !(HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)) || !IsCandidate(request.Path))
        {
            await next(context);
            return;
        }

        var options = new LegacyOptions(
            string.Equals(await settings.GetAsync(LegacyRedirectSettings.Mode, context.RequestAborted), "temporary", StringComparison.Ordinal),
            await settings.GetAsync(LegacyRedirectSettings.PlansPageEnabled, context.RequestAborted)
        );
        var query = QueryHelpers
            .ParseQuery(request.QueryString.Value)
            .SelectMany(q => q.Value.Select(v => new KeyValuePair<string, string>(q.Key, v ?? "")))
            .ToList();
        if (LegacyRedirects.Match(request.Path.Value!, query, options) is not { } hit)
        {
            await next(context);
            return;
        }

        context.Items[Traffic.RequestLogMiddleware.RouteOverrideKey] = "legacy:" + hit.Pattern;
        context.Response.StatusCode = LegacyRedirects.StatusOf(hit, options);
        context.Response.Headers.Location = request.PathBase + hit.Location;
    }

    private static bool IsCandidate(PathString path)
    {
        var value = path.Value;
        if (string.IsNullOrEmpty(value) || value.Length < 2)
            return false;
        var end = value.IndexOf('/', 1);
        return LegacyRedirects.FirstSegments.Contains((end < 0 ? value[1..] : value[1..end]).ToLowerInvariant());
    }
}
