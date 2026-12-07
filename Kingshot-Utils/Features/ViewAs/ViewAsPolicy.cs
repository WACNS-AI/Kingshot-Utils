using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Access;
using Microsoft.AspNetCore.Authorization;

namespace Kingshot_Utils.Features.ViewAs;

/// <summary>Why <see cref="ViewAsPolicy"/> refused a request made while viewing as a user.</summary>
public enum ViewAsBlock
{
    None,

    /// <summary>Read-only mode: only GET and HEAD are served (plus the three exceptions).</summary>
    ReadOnly,

    /// <summary>A page or action that is never available while viewing, in either mode.</summary>
    Forbidden,
}

/// <summary>
/// What may be requested while the owner views as a user. Pure (path, method, endpoint, mode), so it is tested without a server.
/// Paths match on whole segments, case-insensitively, ignoring a trailing or doubled slash.
/// </summary>
public static class ViewAsPolicy
{
    public const string StopPath = "/view-as/stop";

    /// <summary>Never available while viewing, in any mode (see docs/superpowers/specs/2026-12-06-admin-view-as-user-design.md, section 4).</summary>
    public static readonly IReadOnlyList<string> NeverPrefixes =
    [
        "/admin", // the admin area, its login/claim/logout, and so a nested start
        "/signin", // sign-in, provider challenges and the callback (the one GET that changes state)
        "/account/link",
        "/account/unlink",
        "/account/primary-email",
        "/account/password", // change or remove the email sign-in password
        "/account/set-password", // a set-password link: its token is a credential
        "/account/delete",
        "/account/claim", // the governor claim / verify flow
        "/privacy/delete-data",
        "/privacy/remove-player",
        "/plans", // plan and billing
    ];

    /// <summary>Unsafe requests that read-only mode still serves: Stop, sign-out (which only ends the view) the language switch and Forget on this device (browser cookies).</summary>
    private static readonly string[] ReadOnlyExempt = [StopPath, "/signout", "/language/set", "/appearance/forget"];

    /// <summary>
    /// The account area: in full access only these unsafe requests are served there. Anything added under <c>/account</c> later
    /// (a password, an email, a new sign-in method) is refused until it is listed here on purpose: the account area fails closed.
    /// </summary>
    public static readonly IReadOnlyList<string> AccountWritesAllowed = ["/account/home", "/account/player"];

    private const string AccountArea = "/account";

    public static ViewAsBlock Check(string method, string? path, Endpoint? endpoint, ViewAsMode mode)
    {
        var normal = Normalize(path);
        if (NeverPrefixes.Any(p => Under(normal, p)) || IsOwnerGuarded(endpoint))
            return ViewAsBlock.Forbidden;

        var unsafeMethod = !HttpMethods.IsGet(method) && !HttpMethods.IsHead(method);
        if (unsafeMethod && Under(normal, AccountArea) && !AccountWritesAllowed.Any(p => Under(normal, p)))
            return ViewAsBlock.Forbidden;

        if (mode == ViewAsMode.ReadOnly && unsafeMethod)
        {
            return HttpMethods.IsPost(method) && ReadOnlyExempt.Any(p => Under(normal, p)) ? ViewAsBlock.None : ViewAsBlock.ReadOnly;
        }

        return ViewAsBlock.None;
    }

    /// <summary>
    /// An endpoint guarded by anything but the site-wide rule: a named policy (the owner policies all authenticate the owner's own
    /// Admin cookie, so the authorization middleware would admit them through it) or the Admin scheme itself. Fails closed: a policy
    /// added later is refused while viewing until it is shown to be safe and the site-wide one is the only exception.
    /// </summary>
    public static bool IsOwnerGuarded(Endpoint? endpoint) =>
        endpoint is not null
        && endpoint
            .Metadata.GetOrderedMetadata<IAuthorizeData>()
            .Any(a =>
                (a.Policy is { Length: > 0 } p && !string.Equals(p, AccessPolicies.Site, StringComparison.Ordinal))
                || (a.AuthenticationSchemes ?? "").Split(',', StringSplitOptions.TrimEntries).Contains(AdminAuth.Scheme, StringComparer.Ordinal)
            );

    public static string Normalize(string? path)
    {
        var parts = (path ?? "/").Split('/', StringSplitOptions.RemoveEmptyEntries);
        return "/" + string.Join('/', parts);
    }

    private static bool Under(string normalPath, string prefix) =>
        normalPath.Equals(prefix, StringComparison.OrdinalIgnoreCase)
        || (normalPath.Length > prefix.Length && normalPath[prefix.Length] == '/' && normalPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
}
