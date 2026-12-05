namespace Kingshot_Utils.Features.Theming;

/// <summary>What the theme studio form draws: the themes on offer (Auto first), the one in use and the page to come back to.</summary>
public sealed record ThemeStudioVm(IReadOnlyList<ThemeId> Themes, ThemeId Current, string ReturnUrl);
