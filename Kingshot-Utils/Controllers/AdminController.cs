using System.Security.Claims;
using Kingshot_Utils.Admin;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

[Route("admin")]
public sealed class AdminController(AdminCredentialService credentials, LoginThrottle throttle) : Controller
{
    private string ClientKey => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    [HttpGet("")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    public IActionResult Index() => View();

    [HttpGet("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(string? returnUrl, CancellationToken ct) =>
        View(await BuildAsync(returnUrl, LoginOutcome.None, ct));

    [HttpPost("login")]
    [AllowAnonymous]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login([FromForm] string? password, [FromForm] string? returnUrl, CancellationToken ct)
    {
        if (!await credentials.IsConfiguredAsync(ct))
        {
            return View(await BuildAsync(returnUrl, LoginOutcome.None, ct));
        }

        var key = ClientKey;
        if (throttle.IsLockedOut(key))
        {
            return View(await BuildAsync(returnUrl, LoginOutcome.LockedOut, ct));
        }

        if (!await credentials.VerifyAsync(password ?? "", ct))
        {
            throttle.RecordFailure(key);
            var outcome = throttle.IsLockedOut(key) ? LoginOutcome.LockedOut : LoginOutcome.WrongPassword;
            return View(await BuildAsync(returnUrl, outcome, ct));
        }

        throttle.Reset(key);
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner")], AdminAuth.Scheme);
        await HttpContext.SignInAsync(AdminAuth.Scheme, new ClaimsPrincipal(identity));

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : Redirect("/admin");
    }

    [HttpPost("logout")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout()
    {
        await HttpContext.SignOutAsync(AdminAuth.Scheme);
        return Redirect("/");
    }

    private async Task<LoginViewModel> BuildAsync(string? returnUrl, LoginOutcome outcome, CancellationToken ct) =>
        new(await credentials.IsConfiguredAsync(ct), outcome, Url.IsLocalUrl(returnUrl) ? returnUrl : null);
}

public enum LoginOutcome { None, WrongPassword, LockedOut }

public sealed record LoginViewModel(bool IsConfigured, LoginOutcome Outcome, string? ReturnUrl);
