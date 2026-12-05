namespace Kingshot_Utils.Features.Theming;

/// <summary>Decides which theme a request is rendered in (the signed-in choice, the cookie, then the site default).</summary>
public interface IThemeResolver
{
    Task<ThemeId> ResolveAsync(HttpContext ctx, CancellationToken ct);
}
