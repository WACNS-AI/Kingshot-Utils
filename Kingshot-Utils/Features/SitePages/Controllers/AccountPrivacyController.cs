using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.Privacy;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.SitePages.Controllers;

/// <summary>
/// <c>/account/privacy</c> (signed in): "What we hold about you", one row per store with how many rows and when it last changed, a Clear button where
/// one click may clear it, and the player's opt-out block. A visitor who is not signed in goes to sign-in and comes back. Never cached.
/// </summary>
[Route("account/privacy")]
public sealed class AccountPrivacyController(
    CurrentVisitor visitor,
    IMeAccessor me,
    PrivacyService privacy,
    IOptOutService optOut,
    IAccessService access,
    ILogger<AccountPrivacyController> logger
) : Controller
{
    /// <summary>The feature key that gates this page (spec section 9; audience <c>signed-in</c>, not previewable).</summary>
    public const string FeatureKey = "account.privacy";

    /// <summary>
    /// Null when the page may run. A signed-out visitor goes to sign-in and comes back (the page's own rule, before the feature gate); an owner who hid
    /// the feature gets a 404, any other failed gate the usual gate page.
    /// </summary>
    private async Task<IActionResult?> BlockedAsync(CancellationToken ct)
    {
        if (visitor.UserId is null)
            return Redirect("/signin?returnUrl=" + Uri.EscapeDataString("/account/privacy"));
        return await access.GateAsync(FeatureKey, ct) switch
        {
            FeatureGate.Allowed => null,
            FeatureGate.Hidden => NotFound(),
            var gate => View("FeatureGatePage", gate.AsNotice()),
        };
    }

    [HttpGet("")]
    public async Task<IActionResult> Index(string? cleared, int n, string? back, string? error, CancellationToken ct)
    {
        if (await BlockedAsync(ct) is { } blocked)
            return blocked;
        var userId = visitor.UserId!.Value;
        PrivateHeaders();
        var rows = await privacy.MineAsync(userId, ct);
        var ctx = await me.GetAsync(ct);
        var governor = ctx.Governor;
        var verified = ctx.Level == VerificationLevel.Verified;
        var optedOut = governor?.OptedOut ?? false;
        var canOptBackIn = optedOut && governor is not null && await optOut.CanUndoAsync(userId, governor.GovernorId, ct);
        var player = new MyPlayerVm(governor?.GovernorId, optedOut, canOptBackIn, verified);
        var name = cleared is not null && PrivacyCatalog.Find(cleared) is { UserClearable: true } ? cleared : null;
        return View(new MyDataVm(rows, player, name, Math.Clamp(n, 0, 1_000_000), error == "1", back == "1", await privacy.ClearEnabledAsync(ct)));
    }

    /// <summary>Clears one store for this user. An unknown or not clearable key changes nothing and shows the error line.</summary>
    [HttpPost("clear/{key}")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Clear(string key, CancellationToken ct)
    {
        if (await BlockedAsync(ct) is { } blocked)
            return blocked;
        var userId = visitor.UserId!.Value;
        try
        {
            if (await privacy.ClearAsync(userId, key, ct) is { } count)
                return Redirect($"/account/privacy?cleared={Uri.EscapeDataString(key)}&n={count}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Clearing the stored data for key {Key} failed", key);
        }

        return Redirect("/account/privacy?error=1");
    }

    /// <summary>A verified holder who opted out themselves opts back in (the owner undoes any other removal in admin).</summary>
    [HttpPost("opt-in")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> OptBackIn(CancellationToken ct)
    {
        if (await BlockedAsync(ct) is { } blocked)
            return blocked;
        var userId = visitor.UserId!.Value;
        var governor = (await me.GetAsync(ct)).Governor;
        if (governor is null || !await optOut.UndoAsync(userId, governor.GovernorId, ct))
            return Redirect("/account/privacy?error=1");
        return Redirect("/account/privacy?back=1");
    }

    private void PrivateHeaders()
    {
        Response.Headers["Cache-Control"] = "private, no-store";
        Response.Headers["X-Robots-Tag"] = "noindex";
    }
}
