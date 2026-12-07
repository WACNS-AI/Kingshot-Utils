using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.GiftCodes.Controllers;

/// <summary>
/// The Limits page of the auto-redeem area: switch, rate, retries, pause rules, roster sync, who may register, reCAPTCHA and the
/// service address and key. Saving changes only these settings; the proxy settings and the "use direct" switch have their own pages.
/// </summary>
[Route("admin/gift-redeem")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminRedeemLimitsController(ISiteSettingsService settings, ISecretProtector protector) : Controller
{
    public const int MaxTags = 20;

    private static readonly char[] Separators = [',', ';', ' ', '\n', '\r', '\t'];

    [HttpGet("limits")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(Model(RedeemLimitsForm.From(s), s, [], done == "saved" ? "saved" : null));
    }

    /// <summary>The old address of the settings form (a bookmark or an open tab): the form is on the Limits page now.</summary>
    [HttpGet("settings")]
    public IActionResult OldAddress() => RedirectPermanent(RedeemAdminPages.Limits);

    private static RedeemLimitsPageModel Model(RedeemLimitsForm form, SiteSettings s, IReadOnlyList<string> errors, string? done) =>
        new(form, s.RecaptchaSecretProtected is not null, new RedeemNotices(errors, done));

    [HttpPost("limits")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] RedeemLimitsForm form, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        var errors = new List<string>();
        if (form.PerMinute is not (>= 1 and <= 60))
            errors.Add("PerMinute");
        if (form.MaxRetries is not (>= 0 and <= 10))
            errors.Add("Retries");
        if (form.RetryDelayMinutes is not (>= 1 and <= 1440))
            errors.Add("Delay");
        // A form without a field keeps the stored value.
        var parallelCalls = form.ParallelCalls ?? current.GiftRedeemParallelCalls;
        if (parallelCalls is not (>= RedeemLimits.ParallelMin and <= RedeemLimits.ParallelMax))
            errors.Add("ParallelCalls");
        var proxyMaxRest = form.ProxyMaxRestMinutes ?? current.GiftRedeemProxyMaxRestMinutes;
        if (proxyMaxRest is not (>= RedeemLimits.MaxRestMin and <= RedeemLimits.MaxRestMax))
            errors.Add("MaxRest");
        if (form.PauseAfterInvalid is not (>= 1 and <= 20))
            errors.Add("Invalid");
        if (form.SyncHours is not (>= 1 and <= 720))
            errors.Add("SyncHours");
        if (!Enum.TryParse<GiftRedeemAudience>(form.WhoMayRegister, ignoreCase: false, out var audience) || !Enum.IsDefined(audience))
            errors.Add("Audience");
        var leavers = current.GiftRedeemSyncLeavers; // a form without the field keeps the stored choice
        if (
            !string.IsNullOrEmpty(form.SyncLeavers)
            && (!Enum.TryParse(form.SyncLeavers, ignoreCase: false, out leavers) || !Enum.IsDefined(leavers))
        )
            errors.Add("Leavers");
        var tags = (form.AllianceTags ?? "")
            .Split(Separators, StringSplitOptions.RemoveEmptyEntries)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (tags.Count > MaxTags || tags.Any(t => t.Length > IdParsing.AllianceTagMaxLength))
            errors.Add("Tags");
        var endpoint = form.Endpoint?.Trim();
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != "https")
            errors.Add("Endpoint");
        var signingKey = form.SigningKey?.Trim();
        if (string.IsNullOrEmpty(signingKey) || signingKey.Length > 100)
            errors.Add("SigningKey");

        var siteKey = string.IsNullOrWhiteSpace(form.RecaptchaSiteKey) ? null : form.RecaptchaSiteKey.Trim();
        var secret = string.IsNullOrWhiteSpace(form.RecaptchaSecret) ? null : form.RecaptchaSecret.Trim();
        if (siteKey is { Length: > 100 } || secret is { Length: > 100 })
            errors.Add("Recaptcha");
        var hasSecret = secret is not null || current.RecaptchaSecretProtected is not null;
        if (form.RecaptchaEnabled && (siteKey is null || !hasSecret))
            errors.Add("RecaptchaKeys");
        if (form.RecaptchaMinScore is not (>= 0 and <= 1))
            errors.Add("Score");
        var kind = RecaptchaKind.Checkbox; // a form without the field keeps the v2 checkbox
        if (
            !string.IsNullOrEmpty(form.RecaptchaKind)
            && (!Enum.TryParse(form.RecaptchaKind, ignoreCase: false, out kind) || !Enum.IsDefined(kind))
        )
            errors.Add("RecaptchaKind");

        if (errors.Count > 0)
        {
            Response.StatusCode = StatusCodes.Status400BadRequest;
            form.RecaptchaSecret = null; // never echoed back
            return View("Index", Model(form, current, errors, null));
        }

        await settings.SaveAsync(
            current with
            {
                GiftRedeemEnabled = form.Enabled,
                GiftRedeemPerMinute = form.PerMinute!.Value,
                GiftRedeemMaxRetries = form.MaxRetries!.Value,
                GiftRedeemRetryDelayMinutes = form.RetryDelayMinutes!.Value,
                GiftRedeemParallelCalls = parallelCalls,
                GiftRedeemProxyMaxRestMinutes = proxyMaxRest,
                GiftRedeemPauseAfterInvalid = form.PauseAfterInvalid!.Value,
                GiftRedeemWhoMayRegister = audience,
                GiftRedeemAllianceTags = tags,
                GiftRedeemSyncHours = form.SyncHours!.Value,
                RosterSyncPaused = form.RosterSyncPaused ?? current.RosterSyncPaused,
                GiftRedeemSyncLeavers = leavers,
                GiftRedeemEndpoint = endpoint!,
                GiftRedeemSigningKey = signingKey!,
                RecaptchaEnabled = form.RecaptchaEnabled,
                RecaptchaKind = kind,
                RecaptchaSiteKey = siteKey,
                RecaptchaSecretProtected = secret is null
                    ? current.RecaptchaSecretProtected
                    : protector.Protect(SecretPurposes.RecaptchaSecret, secret),
                RecaptchaMinScore = form.RecaptchaMinScore!.Value,
            },
            ct
        );
        return Redirect(RedeemAdminPages.Limits + "?done=saved");
    }
}
