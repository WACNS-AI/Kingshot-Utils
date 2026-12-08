using System.Globalization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Localization;

/// <summary>
/// Runs right after request localization: replaces <see cref="CultureInfo.CurrentCulture"/> with a cached clone that carries the
/// language's number style (<c>i18n.number_styles</c>). Every existing <c>ToString("N0")</c> then prints like the display helpers,
/// with no edits. The UI culture (which picks the texts) is left alone. A settings read that fails leaves the culture as it is.
/// </summary>
public sealed class NumberStyleMiddleware(RequestDelegate next, ILogger<NumberStyleMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context, ISettings settings)
    {
        try
        {
            var styles = LanguageNumberStyles.Parse(await settings.GetAsync(I18nSettings.NumberStyleList, context.RequestAborted));
            LanguageNumberStyles.Use(styles);
            CultureInfo.CurrentCulture = LanguageNumberStyles.For(CultureInfo.CurrentCulture, styles);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The number styles could not be read; the culture's own format applies");
        }

        await next(context);
    }
}
