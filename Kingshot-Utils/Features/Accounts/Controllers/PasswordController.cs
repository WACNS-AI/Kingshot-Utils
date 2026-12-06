using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.Accounts.Controllers;

/// <summary>
/// Email and password: signing in and signing up on the sign-in page, the page a set-password link opens, and the account page's
/// change and remove. The cookie is always made by <see cref="UserSignIn"/>. Nothing here writes an email, a password or a token to a log.
/// </summary>
public sealed class PasswordController(
    PasswordAccountService passwords,
    AccountService accounts,
    ISiteSettingsService settings,
    LoginThrottle throttle,
    AuditLog audit,
    AuthProviderStore providers,
    IUserPreferenceStore preferences,
    CurrentVisitor visitor,
    TimeProvider time
) : Controller
{
    private const string SignInView = "~/Features/Accounts/Views/Account/SignIn.cshtml";

    // ------------------------------------------------------------- sign in --
    [HttpPost("signin/password")]
    [AllowAnonymous] // reachable while the site is behind sign-in (SiteSettings.RequireSignIn)
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SignIn(
        [FromForm] string? email,
        [FromForm] string? password,
        [FromForm] string? returnUrl,
        CancellationToken ct
    )
    {
        var s = await settings.GetAsync(ct);
        if (!s.PasswordSigninEnabled)
            return NotFound();
        var safe = SafeReturnUrl(returnUrl);
        if (visitor.UserId is not null)
            return LocalRedirect(safe);

        var key = ThrottleKey("pw-");
        if (await throttle.IsLockedOutAsync(key, ct))
        {
            await WriteAuditAsync("auth.password-signin", "ip-locked");
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return Page(safe, new PasswordFormModel(s.PasswordMinLength, s.PasswordSignupEnabled) { Email = email, SignInError = "ip" });
        }

        var result = await passwords.SignInAsync(email, password, ct);
        switch (result.Status)
        {
            case PasswordSignInStatus.Success:
                // The address's failure count is deliberately NOT cleared here: anyone with one working account could otherwise
                // sign in between guesses and try passwords against every other account from one address without ever being
                // throttled. The count lapses on its own (LoginThrottle.LockDuration).
                AuditLog.Annotate(HttpContext, actorUserId: result.User!.Id, actorName: result.User.DisplayName);
                await WriteAuditAsync("auth.password-signin", "ok", $"user={result.User.Id}");
                await UserSignIn.SignInAsync(HttpContext, result.User, time);
                await SignInTheme.ApplyAsync(HttpContext, preferences, result.User.Id, ct);
                return LocalRedirect(safe);

            case PasswordSignInStatus.Banned:
                await WriteAuditAsync("auth.password-signin", "banned", $"user={result.UserId}");
                return Page(
                    safe,
                    new PasswordFormModel(s.PasswordMinLength, s.PasswordSignupEnabled) { Email = email, SignInError = "banned" }
                );

            default:
                await throttle.RecordFailureAsync(key, ct);
                await WriteAuditAsync(
                    "auth.password-signin",
                    result.Status switch
                    {
                        PasswordSignInStatus.Locked => "locked",
                        PasswordSignInStatus.WrongPassword => "wrong-password",
                        _ => "unknown",
                    },
                    result.UserId is { } id ? $"user={id}" : null
                );
                // One message for an unknown email, a wrong password and a locked account.
                return Page(
                    safe,
                    new PasswordFormModel(s.PasswordMinLength, s.PasswordSignupEnabled) { Email = email, SignInError = "invalid" }
                );
        }
    }

    [HttpPost("signin/password/new")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SignUp(
        [FromForm] string? displayName,
        [FromForm] string? email,
        [FromForm] string? password,
        [FromForm] string? confirmPassword,
        [FromForm] string? returnUrl,
        CancellationToken ct
    )
    {
        var s = await settings.GetAsync(ct);
        if (!s.PasswordSigninEnabled || !s.PasswordSignupEnabled)
            return NotFound();
        var safe = SafeReturnUrl(returnUrl);
        if (visitor.UserId is not null)
            return LocalRedirect(safe);

        PasswordFormModel Form(string error) =>
            new(s.PasswordMinLength, true)
            {
                SignUpError = error,
                SignUpName = displayName,
                SignUpEmail = email,
            };

        // Every attempt counts toward a small per-address cap, so accounts cannot be made in bulk from one connection.
        var key = ThrottleKey("pwn-");
        if (await throttle.IsLockedOutAsync(key, ct))
        {
            Response.StatusCode = StatusCodes.Status429TooManyRequests;
            return Page(safe, Form("ip"));
        }

        await throttle.RecordFailureAsync(key, ct);
        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            return Page(safe, Form("mismatch"));

        var result = await passwords.SignUpAsync(displayName, email, password, ct);
        if (result.Status != SignUpStatus.Created || result.User is not { } user)
        {
            await WriteAuditAsync("auth.password-signup", result.Status.ToString().ToLowerInvariant());
            return Page(
                safe,
                Form(
                    result.Status switch
                    {
                        SignUpStatus.EmailTaken => "taken",
                        SignUpStatus.Weak => "weak." + result.Problem,
                        SignUpStatus.InvalidName => "name",
                        _ => "invalid",
                    }
                )
            );
        }

        AuditLog.Annotate(HttpContext, actorUserId: user.Id, actorName: user.DisplayName);
        await WriteAuditAsync("auth.password-signup", "created", $"user={user.Id}");
        await UserSignIn.SignInAsync(HttpContext, user, time);
        return LocalRedirect(safe);
    }

    private ViewResult Page(string returnUrl, PasswordFormModel form) =>
        View(SignInView, new SignInModel(EnabledProviders(), returnUrl, null) { Password = form });

    private List<string> EnabledProviders() => providers.GetAll().Where(p => p.Enabled).Select(p => p.Provider).ToList();

    // ------------------------------------------------------ set-password link --
    [HttpGet("account/set-password/{token}")]
    [AllowAnonymous] // the link is the credential; it works from any browser, signed in or not
    public async Task<IActionResult> SetPasswordPage(string token, CancellationToken ct)
    {
        Private();
        if (await passwords.PeekLinkAsync(token, ct) is not { } info)
            return Invalid();
        var s = await settings.GetAsync(ct);
        return View("SetPassword", new SetPasswordModel(token, info.Email, s.PasswordMinLength));
    }

    [HttpPost("account/set-password/{token}")]
    [AllowAnonymous]
    [Audit("auth.password-set")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetPassword(
        string token,
        [FromForm] string? password,
        [FromForm] string? confirmPassword,
        CancellationToken ct
    )
    {
        Private();
        var s = await settings.GetAsync(ct);
        var result = await passwords.SetPasswordWithLinkAsync(token, password, confirmPassword, ct);
        switch (result.Status)
        {
            case SetPasswordStatus.Set when result.User is { } user:
                AuditLog.Annotate(HttpContext, outcome: "ok", actorUserId: user.Id, actorName: user.DisplayName);
                if (!s.PasswordSigninEnabled)
                    return View("SetPassword", new SetPasswordModel(token, user.PasswordEmail ?? "", s.PasswordMinLength) { Done = true });
                await UserSignIn.SignInAsync(HttpContext, user, time);
                await SignInTheme.ApplyAsync(HttpContext, preferences, user.Id, ct);
                return Redirect("/account?r=passwordset");

            case SetPasswordStatus.Weak
            or SetPasswordStatus.Mismatch:
                AuditLog.Annotate(HttpContext, outcome: "refused");
                var info = await passwords.PeekLinkAsync(token, ct);
                if (info is null)
                    return Invalid();
                return View(
                    "SetPassword",
                    new SetPasswordModel(token, info.Email, s.PasswordMinLength)
                    {
                        Error = result.Status == SetPasswordStatus.Mismatch ? "mismatch" : "weak." + result.Problem,
                    }
                );

            default:
                AuditLog.Annotate(HttpContext, outcome: "invalid-link");
                return Invalid();
        }
    }

    private IActionResult Invalid()
    {
        Response.StatusCode = StatusCodes.Status404NotFound;
        return View("SetPasswordInvalid");
    }

    /// <summary>A page whose address is a secret: not stored, not indexed, and no referrer sent from it.</summary>
    private void Private()
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        Response.Headers["X-Robots-Tag"] = "noindex";
    }

    // ------------------------------------------------------ change and remove --
    [HttpPost("account/password/change")]
    [Audit("account.password-change")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Change(
        [FromForm] string? currentPassword,
        [FromForm] string? newPassword,
        [FromForm] string? confirmPassword,
        CancellationToken ct
    )
    {
        var userId = visitor.UserId!.Value;
        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
            return Redirect("/account?r=passwordmismatch#acct-password");

        var status = await passwords.ChangePasswordAsync(userId, currentPassword, newPassword, ct);
        if (status != ChangePasswordStatus.Changed)
        {
            return Redirect(
                status switch
                {
                    ChangePasswordStatus.WrongCurrent => "/account?r=passwordwrong#acct-password",
                    ChangePasswordStatus.Locked => "/account?r=passwordlocked#acct-password",
                    ChangePasswordStatus.Weak => "/account?r=passwordweak#acct-password",
                    _ => "/account",
                }
            );
        }

        await ResignInAsync(userId, ct);
        return Redirect("/account?r=passwordchanged#acct-password");
    }

    [HttpPost("account/password/remove")]
    [Audit("account.password-remove")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Remove(CancellationToken ct)
    {
        var userId = visitor.UserId!.Value;
        switch (await passwords.RemovePasswordAsync(userId, ct))
        {
            case RemovePasswordStatus.Removed:
                await ResignInAsync(userId, ct);
                return Redirect("/account?r=passwordremoved#acct-password");
            case RemovePasswordStatus.LastSignInMethod:
                return Redirect("/account?r=passwordlast#acct-password");
            default:
                return Redirect("/account");
        }
    }

    /// <summary>The stamp changed, which ends every session; this browser takes the new one so it stays signed in.</summary>
    private async Task ResignInAsync(long userId, CancellationToken ct)
    {
        if (await accounts.GetAsync(userId, ct) is { BannedUtc: null } fresh)
            await UserSignIn.SignInAsync(HttpContext, fresh, time);
        else
            await HttpContext.SignOutAsync(AuthSchemes.User);
    }

    // ------------------------------------------------------------- helpers --
    private string SafeReturnUrl(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? returnUrl! : "/";

    /// <summary>The visitor's address, shortened to a key that fits the throttle table whatever the address looks like.</summary>
    private string ThrottleKey(string prefix) => ThrottleKeyFor(prefix, ClientIp.Address(HttpContext));

    /// <summary>
    /// The throttle key for an address. An IPv6 address counts by its /64 network: one connection is usually handed a whole /64,
    /// so keying the full address would let it take a fresh counter for every guess.
    /// </summary>
    internal static string ThrottleKeyFor(string prefix, IPAddress? ip)
    {
        var text = "unknown";
        if (ip is { AddressFamily: AddressFamily.InterNetworkV6 })
        {
            var bytes = ip.GetAddressBytes();
            Array.Clear(bytes, 8, 8);
            text = new IPAddress(bytes) + "/64";
        }
        else if (ip is not null)
        {
            text = ip.ToString();
        }

        return prefix + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    private Task WriteAuditAsync(string action, string outcome, string? target = null) =>
        audit.WriteAsync(HttpContext, action, target, null, outcome);
}
