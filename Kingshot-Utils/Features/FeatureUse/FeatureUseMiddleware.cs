using Kingshot_Utils.Settings;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Localization;

namespace Kingshot_Utils.Features.FeatureUse;

/// <summary>
/// Adds one to the feature-use counter when a page of the catalog was shown: a GET answered with a 2xx HTML page, not a static file, not a
/// bot (unless switched on), and the owner's own visits only when the settings say so. It reads the language from the request-culture
/// feature, which the localization middleware (later in the pipeline) leaves on the context. It keeps no address, id or query string, and
/// it never slows or fails a request.
/// </summary>
public sealed class FeatureUseMiddleware(RequestDelegate next, FeatureUseCounter counter, ISettings settings, TimeProvider time)
{
    public async Task InvokeAsync(HttpContext context)
    {
        await next(context);
        try
        {
            Count(context);
        }
        catch
        {
            // The counts are a by-product; they never change what the visitor gets.
        }
    }

    private void Count(HttpContext context)
    {
        if (!settings.Current(FeatureUseSettings.Enabled) || !HttpMethods.IsGet(context.Request.Method))
            return;
        if (IsScriptFetch(context.Request))
            return; // a page's own script asking for HTML (search suggestions, recents, a card refresh) is not a page view
        var status = context.Response.StatusCode;
        if (status is < 200 or > 299 || context.Response.ContentType?.StartsWith("text/html", StringComparison.OrdinalIgnoreCase) != true)
            return;
        var path = context.Request.Path.Value;
        if (path is null || RequestLogMiddleware.IsStatic(path))
            return;
        if (context.Features.Get<IRequestCultureFeature>()?.RequestCulture.UICulture.Name is not { Length: > 0 } lang)
            return; // no localization ran: not a page the site showed

        var viewing = Features.ViewAs.ViewAsState.Of(context) is not null;
        var role = viewing ? FeatureUseClassifier.Owner : FeatureUseClassifier.Role(context.User);
        if (role == FeatureUseClassifier.Owner && !settings.Current(FeatureUseSettings.CountOwner))
            return;
        if (!settings.Current(FeatureUseSettings.CountBots) && UserAgentInfo.Parse(context.Request.Headers.UserAgent.ToString()).IsBot)
            return;
        if (FeatureUseClassifier.Feature(path) is not { } feature)
            return;

        counter.Add(
            new FeatureUseKey(FeatureUseClassifier.WeekStart(time.GetUtcNow().UtcDateTime), feature, lang.ToLowerInvariant(), role)
        );
    }

    /// <summary>
    /// True for a request made by script, not by opening a page: it carries <c>X-Requested-With</c>, or the browser marks it with a
    /// <c>Sec-Fetch-Mode</c> other than <c>navigate</c>. A request without the header (an older browser, a crawler) counts as a page.
    /// </summary>
    internal static bool IsScriptFetch(HttpRequest request)
    {
        if (request.Headers.ContainsKey("X-Requested-With"))
            return true;
        var mode = request.Headers["Sec-Fetch-Mode"].ToString();
        return mode.Length > 0 && !string.Equals(mode, "navigate", StringComparison.OrdinalIgnoreCase);
    }
}
