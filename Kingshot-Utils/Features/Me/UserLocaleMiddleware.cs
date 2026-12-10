using System.Globalization;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Localization;
using Microsoft.AspNetCore.Localization;

namespace Kingshot_Utils.Features.Me;

/// <summary>
/// A signed-in user on a device with no language cookie gets the language saved in <c>user_locale</c>: the cookie is set and this
/// request already renders in it. Runs after authentication, on page requests only. A marker cookie stops the lookup repeating
/// for users who saved nothing, and a cookie the user already has always wins.
/// </summary>
public sealed class UserLocaleMiddleware(RequestDelegate next, ILogger<UserLocaleMiddleware> logger)
{
    public const string CheckedCookie = "ku_locale_checked";

    public async Task InvokeAsync(HttpContext context, CurrentVisitor visitor, UserLocaleStore locales, SafeSiteSettings settings)
    {
        if (
            visitor.UserId is { } userId
            && HttpMethods.IsGet(context.Request.Method)
            && context.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)
            && !context.Request.Cookies.ContainsKey(CookieRequestCultureProvider.DefaultCookieName)
            && !context.Request.Cookies.ContainsKey(CheckedCookie)
        )
        {
            try
            {
                var saved = (await locales.GetAsync(userId, context.RequestAborted))?.Culture;
                var chosen = SiteCultures
                    .Enabled(await settings.GetAsync(context.RequestAborted))
                    .FirstOrDefault(c => string.Equals(c.Name, saved, StringComparison.OrdinalIgnoreCase));
                var options = new CookieOptions
                {
                    IsEssential = true,
                    HttpOnly = true,
                    Secure = context.Request.IsHttps,
                    SameSite = SameSiteMode.Lax,
                    Path = "/",
                };
                if (chosen is not null)
                {
                    options.Expires = DateTimeOffset.UtcNow.AddYears(1);
                    context.Response.Cookies.Append(
                        CookieRequestCultureProvider.DefaultCookieName,
                        CookieRequestCultureProvider.MakeCookieValue(new RequestCulture(chosen.Name)),
                        options
                    );
                    CultureInfo.CurrentCulture = chosen;
                    CultureInfo.CurrentUICulture = chosen;
                    // Later readers of the request culture (the feature-use counts) see the language the page renders in.
                    context.Features.Set<IRequestCultureFeature>(new RequestCultureFeature(new RequestCulture(chosen), null));
                }
                else
                {
                    // Nothing saved: remember that for this browser session so the table is not read on every page.
                    options.Expires = null;
                    context.Response.Cookies.Append(CheckedCookie, "1", options);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Saved language could not be applied");
            }
        }

        await next(context);
    }
}
