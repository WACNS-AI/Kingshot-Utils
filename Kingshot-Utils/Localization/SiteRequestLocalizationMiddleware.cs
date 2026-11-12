using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Localization;

/// <summary>
/// Request localization driven by site settings: supported cultures are <see cref="SiteSettings.EnabledCultures"/>,
/// resolved from the culture cookie, then Accept-Language, then <see cref="SiteSettings.DefaultCulture"/>.
/// The framework middleware is rebuilt only when the settings instance changes (saves replace it).
/// </summary>
public sealed class SiteRequestLocalizationMiddleware(
    RequestDelegate next,
    SafeSiteSettings settings,
    ILoggerFactory loggerFactory)
{
    private volatile Built? _built;

    public async Task InvokeAsync(HttpContext context)
    {
        var current = await settings.GetAsync(context.RequestAborted);

        var built = _built;
        if (built is null || !ReferenceEquals(built.Settings, current))
        {
            built = new Built(current, new RequestLocalizationMiddleware(next, Options.Create(BuildOptions(current)), loggerFactory));
            _built = built;
        }

        await built.Middleware.Invoke(context);
    }

    internal static RequestLocalizationOptions BuildOptions(SiteSettings s)
    {
        var cultures = SiteCultures.Enabled(s).ToList();
        var options = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(SiteCultures.Default(s, cultures)),
            SupportedCultures = cultures,
            SupportedUICultures = cultures,
        };
        options.RequestCultureProviders =
        [
            new CookieRequestCultureProvider { Options = options },
            new AcceptLanguageHeaderRequestCultureProvider { Options = options },
        ];
        return options;
    }

    private sealed record Built(SiteSettings Settings, RequestLocalizationMiddleware Middleware);
}
