using System.Globalization;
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
    ISiteSettingsService settings,
    ILoggerFactory loggerFactory,
    ILogger<SiteRequestLocalizationMiddleware> logger)
{
    private volatile Built? _built;

    public async Task InvokeAsync(HttpContext context)
    {
        SiteSettings current;
        try
        {
            current = await settings.GetAsync(context.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Never let a settings read failure take the page (or the error page) down; fall back to defaults.
            logger.LogWarning(ex, "Site settings unavailable; using default cultures");
            current = new SiteSettings();
        }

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
        var cultures = s.EnabledCultures
            .Select(TryCulture)
            .OfType<CultureInfo>()
            .DistinctBy(c => c.Name)
            .ToList();

        var fallback = TryCulture(s.DefaultCulture) is { } d && cultures.Any(c => c.Name == d.Name)
            ? d
            : cultures.FirstOrDefault() ?? CultureInfo.GetCultureInfo("en");
        if (cultures.Count == 0)
        {
            cultures.Add(fallback);
        }

        var options = new RequestLocalizationOptions
        {
            DefaultRequestCulture = new RequestCulture(fallback),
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

    private static CultureInfo? TryCulture(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        try
        {
            // The game runs on the Gregorian calendar; some cultures (ar-SA) default to another one.
            var culture = (CultureInfo)CultureInfo.GetCultureInfo(name.Trim()).Clone();
            if (culture.DateTimeFormat.Calendar is not GregorianCalendar)
            {
                culture.DateTimeFormat.Calendar =
                    culture.OptionalCalendars.OfType<GregorianCalendar>().FirstOrDefault() ?? new GregorianCalendar();
            }

            return CultureInfo.ReadOnly(culture);
        }
        catch (CultureNotFoundException)
        {
            return null;
        }
    }

    private sealed record Built(SiteSettings Settings, RequestLocalizationMiddleware Middleware);
}
