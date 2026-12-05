namespace Kingshot_Utils.Features.Theming;

/// <summary>The themes a visitor can pick. <see cref="Auto"/> follows the device between Night and Day.</summary>
public enum ThemeId
{
    Auto,
    Night,
    Day,
    Ember,
    Jade,
    Contrast,
}

/// <summary>The attribute and cookie spelling of a <see cref="ThemeId"/> (<c>data-theme</c>, the <c>k_theme</c> cookie).</summary>
public static class ThemeIds
{
    public static IReadOnlyList<ThemeId> All { get; } = [ThemeId.Auto, ThemeId.Night, ThemeId.Day, ThemeId.Ember, ThemeId.Jade, ThemeId.Contrast];

    public static string ToAttr(ThemeId id) =>
        id switch
        {
            ThemeId.Auto => "auto",
            ThemeId.Night => "night",
            ThemeId.Day => "day",
            ThemeId.Ember => "ember",
            ThemeId.Jade => "jade",
            ThemeId.Contrast => "contrast",
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, null),
        };

    /// <summary>Exact lower-case attribute values only: anything else (a garbage cookie, a number, "Night") is not a theme.</summary>
    public static bool TryParse(string? value, out ThemeId id)
    {
        foreach (var candidate in All)
        {
            if (string.Equals(value, ToAttr(candidate), StringComparison.Ordinal))
            {
                id = candidate;
                return true;
            }
        }
        id = ThemeId.Auto;
        return false;
    }
}
