namespace Kingshot_Utils.Features.Theming;

/// <summary>Temporary: every request follows the device. The real resolver (user choice, cookie, site default) replaces it.</summary>
public sealed class DefaultThemeResolver : IThemeResolver
{
    public Task<ThemeId> ResolveAsync(HttpContext ctx, CancellationToken ct) => Task.FromResult(ThemeId.Auto);
}
