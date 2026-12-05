using Kingshot_Utils.Features.Theming;

namespace Kingshot_Utils.Features.Shell;

/// <summary>
/// The ground colour of each theme, for <c>&lt;meta name="theme-color"&gt;</c> (the browser bar takes it). Kept equal to
/// <c>--k-bg</c> in wwwroot/css/v2/app/02-themes.css by a test.
/// </summary>
public static class ThemeColors
{
    public const string Night = "#000000";
    public const string Day = "#f5f5f7";

    public static string Ground(ThemeId theme) =>
        theme switch
        {
            ThemeId.Night => Night,
            ThemeId.Auto => Night,
            ThemeId.Day => Day,
            ThemeId.Ember => "#0c0605",
            ThemeId.Jade => "#030a07",
            ThemeId.Contrast => "#000000",
            _ => throw new ArgumentOutOfRangeException(nameof(theme), theme, null),
        };

    /// <summary>
    /// The metas to write: <c>auto</c> follows the device, so it gets a night and a day one told apart by a media query; every
    /// other theme gets one, with no query.
    /// </summary>
    public static IReadOnlyList<(string Color, string? Media)> Metas(ThemeId theme) =>
        theme == ThemeId.Auto
            ? [(Night, "(prefers-color-scheme: dark)"), (Day, "(prefers-color-scheme: light)")]
            : [(Ground(theme), null)];
}
