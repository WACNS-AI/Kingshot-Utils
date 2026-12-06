using Kingshot_Utils.Features.Accounts;
using Microsoft.AspNetCore.Authentication;

namespace Kingshot_Utils.Features.ViewAs;

/// <summary>
/// While the owner views as a user, authenticating the site cookie scheme answers with the user's principal, not the owner's cookie.
/// The authorization middleware does that for endpoints that name a scheme (<c>[Authorize(AuthenticationSchemes = "User")]</c>:
/// the account and advisor pages); without this they would see the owner's cookie (or none, for the password-only owner, and send
/// the visit to sign-in). Every other scheme, challenge, sign-in and sign-out goes to the stock service unchanged.
/// </summary>
public sealed class ViewAsAuthenticationService(IAuthenticationService inner) : IAuthenticationService
{
    public Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme)
    {
        if (ViewAsState.Of(context) is { } viewing && (scheme is null || scheme == AuthSchemes.User))
            return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(viewing.Principal, AuthSchemes.User)));
        return inner.AuthenticateAsync(context, scheme);
    }

    public Task ChallengeAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
        inner.ChallengeAsync(context, scheme, properties);

    public Task ForbidAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
        inner.ForbidAsync(context, scheme, properties);

    /// <summary>
    /// While viewing, the site cookie in this browser is the owner's own. Writing it would either sign the owner's browser in as the
    /// user for 30 days, outliving the view and its audit, or sign the owner out. Neither may happen from inside a view, so a site
    /// sign-in is refused outright and a site sign-out is ignored (the view's own Stop and sign-out end the view instead).
    /// </summary>
    public Task SignInAsync(HttpContext context, string? scheme, System.Security.Claims.ClaimsPrincipal principal, AuthenticationProperties? properties)
    {
        if (ViewAsState.Of(context) is not null && IsSiteScheme(scheme))
            throw new InvalidOperationException("The site cookie cannot be signed in while the owner is viewing as a user.");
        return inner.SignInAsync(context, scheme, principal, properties);
    }

    public Task SignOutAsync(HttpContext context, string? scheme, AuthenticationProperties? properties) =>
        ViewAsState.Of(context) is not null && IsSiteScheme(scheme) ? Task.CompletedTask : inner.SignOutAsync(context, scheme, properties);

    private static bool IsSiteScheme(string? scheme) => scheme is null || scheme == AuthSchemes.User;
}
