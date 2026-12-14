using Kingshot_Utils.Features.Plans;
using System.Globalization;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Theming;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Paging;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Kingshot_Utils.Features.Accounts.Controllers;

/// <summary>Sign-in with Google, Discord or Facebook, and the page where a person manages their linked logins.</summary>
public sealed class AccountController(
    AccountService accounts,
    AuthProviderStore providers,
    CurrentVisitor visitor,
    PlanService plans,
    TimeProvider time,
    UserHomeStore homes,
    SafeSiteSettings settings,
    IMightPulseClient mightPulse,
    GovernorLinkStore links,
    GovernorLinkFlow linkFlow,
    GovernorClaimStore claims,
    IUserPreferenceStore preferences,
    ViewAs.ViewAsStore viewAsStore,
    ViewAs.ViewAsService viewAs,
    PasswordAccountService passwords,
    Me.IMeAccessor me,
    Me.UserLocaleStore locales,
    Features.Notifications.Push.PushSubscriptionStore pushDevices
) : Controller
{
    private const string ProviderItem = "provider";
    private const string ReturnUrlItem = "returnUrl";
    private const string LinkItem = ProviderSignInEvents.LinkItem;
    private const string CallbackPath = "/signin/callback";

    private static readonly string[] SignInErrors = ["denied", "failed", "banned"];
    private static readonly string[] AccountDone =
    [
        "linked",
        "unlinked",
        "primary",
        "already",
        "transferred",
        "home",
        "homecleared",
        "player",
        "playercleared",
        "claimed",
        "withdrawn",
        "passwordset",
        "passwordchanged",
        "passwordremoved",
        "locale",
    ];
    private static readonly string[] AccountErrors =
    [
        "lastlogin",
        "notlinked",
        "other",
        "email",
        "provider",
        "noemail",
        "linkdenied",
        "linkfailed",
        "owner",
        "homekingdom",
        "homealliance",
        "playerid",
        "playernotfound",
        "playerheld",
        "claimsoff",
        "claimfree",
        "timezone",
        "passwordwrong",
        "passwordweak",
        "passwordmismatch",
        "passwordlocked",
        "passwordlast",
    ];
    private static readonly string[] ClaimErrors = ["file", "type", "size", "limit", "duplicate"];

    // -------------------------------------------------------------- sign in --
    [HttpGet("signin")]
    [AllowAnonymous] // reachable while the site is behind sign-in (SiteSettings.RequireSignIn)
    public async Task<IActionResult> SignInPage(string? returnUrl, string? error, CancellationToken ct)
    {
        var safe = SafeReturnUrl(returnUrl);
        if (visitor.UserId is not null)
        {
            return LocalRedirect(safe);
        }

        // While the whole site is behind sign-in, this is the page every crawler lands on: keep it out of search results.
        if ((await settings.GetAsync(ct)).RequireSignIn)
        {
            Response.Headers["X-Robots-Tag"] = "noindex";
        }

        var s = await settings.GetAsync(ct);
        return View(
            "SignIn",
            new SignInModel(EnabledProviders(), safe, Whitelist(error, SignInErrors))
            {
                Password = s.PasswordSigninEnabled ? new PasswordFormModel(s.PasswordMinLength, s.PasswordSignupEnabled) : null,
            }
        );
    }

    [HttpPost("signin/{provider}")]
    [AllowAnonymous] // reachable while the site is behind sign-in (SiteSettings.RequireSignIn)
    [ValidateAntiForgeryToken]
    public IActionResult StartSignIn(string provider, [FromForm] string? returnUrl)
    {
        if (EnabledProvider(provider) is not { } name)
            return NotFound();
        return Challenge(ChallengeProperties(name, SafeReturnUrl(returnUrl), null), name);
    }

    [HttpGet("signin/callback")]
    [AllowAnonymous] // reachable while the site is behind sign-in (SiteSettings.RequireSignIn)
    [Audit("auth.signin")]
    public async Task<IActionResult> Callback(CancellationToken ct)
    {
        var external = await HttpContext.AuthenticateAsync(AuthSchemes.External);
        await HttpContext.SignOutAsync(AuthSchemes.External); // single use, whatever happens next

        var items = external.Properties?.Items;
        if (!external.Succeeded || external.Principal is null || items is null)
            return SignInFailed("failed");
        var linking = items.ContainsKey(LinkItem);

        // A provider switched off during the round-trip is refused like one that was never on.
        if (!items.TryGetValue(ProviderItem, out var providerItem) || EnabledProvider(providerItem) is not { } provider)
            return linking ? Redirect("/account?r=linkfailed") : SignInFailed("failed");
        if (ExternalIdentity.FromPrincipal(provider, external.Principal) is not { } identity)
            return linking ? Redirect("/account?r=linkfailed") : SignInFailed("failed");

        items.TryGetValue(ReturnUrlItem, out var returnItem);
        var returnUrl = SafeReturnUrl(returnItem);

        if (items.TryGetValue(LinkItem, out var linkItem) && linkItem is not null)
        {
            return await LinkCallbackAsync(linkItem, identity, ct);
        }

        var outcome = await accounts.SignInExternalAsync(identity, ct);
        if (outcome is SignInOutcome.EmailInUse inUse)
        {
            return View("EmailInUse", new EmailInUseModel(provider, inUse.ExistingProviders, EnabledProviders()));
        }

        var user = outcome switch
        {
            SignInOutcome.SignedIn s => s.User,
            SignInOutcome.Created c => c.User,
            _ => null, // banned
        };
        if (user is null)
            return SignInFailed("banned");

        AuditLog.Annotate(
            HttpContext,
            outcome: outcome is SignInOutcome.Created ? "created" : "ok",
            actorUserId: user.Id,
            actorName: user.DisplayName,
            target: $"provider={provider}"
        );
        await UserSignIn.SignInAsync(HttpContext, user, time);
        await ApplySavedThemeAsync(user.Id, ct);
        return LocalRedirect(returnUrl);
    }

    private Task ApplySavedThemeAsync(long userId, CancellationToken ct) => SignInTheme.ApplyAsync(HttpContext, preferences, userId, ct);

    private async Task<IActionResult> LinkCallbackAsync(string linkItem, ExternalIdentity identity, CancellationToken ct)
    {
        // Only the account that started the link may finish it, and only while it still exists.
        if (
            !long.TryParse(linkItem, NumberStyles.None, CultureInfo.InvariantCulture, out var linkId)
            || visitor.UserId != linkId
            || await accounts.GetAsync(linkId, ct) is null
        )
        {
            return Redirect("/account?r=linkfailed");
        }

        var code = await accounts.LinkAsync(linkId, identity, ct) switch
        {
            LinkResult.Linked => "linked",
            LinkResult.AlreadyLinkedHere => "already",
            LinkResult.BelongsToAnotherAccount => "other",
            LinkResult.EmailInUse => "email",
            _ => "provider",
        };
        return Redirect($"/account?r={code}");
    }

    [HttpPost("signout")]
    [AllowAnonymous] // reachable while the site is behind sign-in (SiteSettings.RequireSignIn)
    [Audit("auth.signout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SignOutUser([FromForm] string? pushEndpoint, CancellationToken ct)
    {
        // While the owner views as a user, "sign out" ends the view; the owner's own sign-in stays as it was.
        if (ViewAs.ViewAsState.Of(HttpContext) is not null)
        {
            await viewAs.StopAsync(HttpContext, ct);
            return Redirect("/admin/users");
        }

        // The page script sends this browser's push endpoint with the form: its alerts must not outlive the sign-out.
        if (visitor.UserId is { } signingOut && !string.IsNullOrEmpty(pushEndpoint))
            await pushDevices.RemoveByEndpointAsync(signingOut, pushEndpoint, ct);
        await viewAs.EndAllForSignOutAsync(HttpContext, ct); // an owner signing out ends any view they left open
        await HttpContext.SignOutAsync(AuthSchemes.User);
        await HttpContext.SignOutAsync(Kingshot_Utils.Admin.AdminAuth.Scheme); // "Sign out" means out of both cookies
        return Redirect("/");
    }

    // -------------------------------------------------------------- account --
    [HttpGet("account")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    public async Task<IActionResult> Index(string? r, string? id, [FromQuery(Name = "claims")] int? claimsPage, CancellationToken ct)
    {
        var user = await accounts.GetAsync(visitor.UserId!.Value, ct);
        if (user is null)
        {
            await HttpContext.SignOutAsync(AuthSchemes.User);
            return Redirect("/signin");
        }

        var s = await settings.GetAsync(ct);
        var linked = user.Logins.Select(l => l.Provider).ToHashSet(StringComparer.Ordinal);
        var addable = EnabledProviders().Where(p => !linked.Contains(p)).ToList();
        var plan = await plans.EffectiveFor(user.Id, ct);
        var assignment = await plans.AssignmentFor(user.Id, ct);
        return View(
            new AccountModel(
                user,
                addable,
                Whitelist(r, AccountDone),
                Whitelist(r, AccountErrors),
                plan,
                assignment?.PlanId == plan.Id ? assignment.EndsUtc : null,
                await homes.GetAsync(user.Id, ct),
                s.HomeKingdomId,
                await links.GetAsync(user.Id, ct)
            )
            {
                HeldId = r == "playerheld" && IdParsing.TryParseGovernorId(id, out var held) ? held : null,
                ClaimsOpen = ClaimsOpen(s),
                ContactGovernorId = s.ClaimContactGovernorId,
                ClaimsPage = await claims.ForClaimantPagedAsync(user.Id, PageRequest.From(claimsPage, s.ListPageSize), ct),
                Password = await passwords.GetStatusAsync(user.Id, ct),
                PasswordMinLength = s.PasswordMinLength,
                ViewedByOwnerUtc = s.ViewAsNotifyUser ? await viewAsStore.LastViewedAsync(user.Id, ct) : null,
                Me = await me.GetAsync(ct),
                MeIsOfficer = me.IsOfficer(await me.GetAsync(ct)),
                SavedTimeZone = (await locales.GetAsync(user.Id, ct))?.TimeZoneId,
                DeviceHintEnabled = s.MeDeviceHintEnabled,
                MovedAway = await claims.MovedAwayFromAsync(
                    user.Id,
                    time.GetUtcNow().UtcDateTime.AddDays(-s.ClaimNoticeDays),
                    s.ListPageSize,
                    ct
                ),
            }
        );
    }

    [HttpPost("account/link/{provider}")]
    [Audit("account.link")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Link(string provider, CancellationToken ct)
    {
        if (EnabledProvider(provider) is not { } name)
            return NotFound();
        var userId = visitor.UserId!.Value;
        var user = await accounts.GetAsync(userId, ct);
        if (user is null)
            return Redirect("/signin");
        if (user.Logins.Any(l => l.Provider == name))
            return Redirect("/account?r=provider");

        return Challenge(ChallengeProperties(name, "/account", userId), name);
    }

    [HttpPost("account/unlink/{provider}")]
    [Audit("account.unlink")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Unlink(string provider, CancellationToken ct)
    {
        if (KnownProvider(provider) is not { } name)
            return NotFound();
        var userId = visitor.UserId!.Value;
        var user = await accounts.GetAsync(userId, ct);
        if (user is null)
            return Redirect("/signin");
        if (user.Logins.All(l => l.Provider != name))
            return Redirect("/account?r=notlinked");

        var passwordOn = (await settings.GetAsync(ct)).PasswordSigninEnabled;
        return Redirect(
            await accounts.UnlinkAsync(userId, name, ct, passwordCounts: passwordOn) ? "/account?r=unlinked" : "/account?r=lastlogin"
        );
    }

    [HttpPost("account/primary-email/{provider}")]
    [Audit("account.primary-email")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> PrimaryEmail(string provider, CancellationToken ct)
    {
        if (KnownProvider(provider) is not { } name)
            return NotFound();
        return Redirect(
            await accounts.SetPrimaryEmailFromAsync(visitor.UserId!.Value, name, ct) ? "/account?r=primary" : "/account?r=noemail"
        );
    }

    /// <summary>Saves the player's own home kingdom (and optional alliance tag), or clears it to follow the site's home.</summary>
    [HttpPost("account/home")]
    [EnableRateLimiting(Kingshot_Utils.Features.Access.LiveApiRateLimiting.PolicyName)]
    [Audit("account.home")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Home(string? kingdom, string? tag, bool clear, CancellationToken ct)
    {
        var userId = visitor.UserId!.Value;
        if (clear)
        {
            await homes.ClearAsync(userId, ct);
            return Redirect("/account?r=homecleared#acct-home");
        }

        if (!IdParsing.TryParseKingdomId(kingdom, out var kid))
            return Redirect("/account?r=homekingdom#acct-home");

        string? allianceTag = null;
        if (!string.IsNullOrWhiteSpace(tag))
        {
            if (!IdParsing.TryParseAllianceTag(tag, out var parsed))
                return Redirect("/account?r=homealliance#acct-home");
            allianceTag = parsed;
        }

        // One lookup proves the choice exists: the alliance when a tag is given (it carries its kingdom), else the kingdom.
        var found = allianceTag is not null
            ? (await mightPulse.GetAllianceAsync(kid, allianceTag, AllianceIncludes.Info, ct: ct)).Status
            : (await mightPulse.GetKingdomAsync(kid, ct: ct)).Status;
        if (found == MightPulseStatus.NotFound)
            return Redirect(allianceTag is null ? "/account?r=homekingdom#acct-home" : "/account?r=homealliance#acct-home");

        await homes.SetAsync(userId, kid, allianceTag, ct);
        return Redirect("/account?r=home#acct-home");
    }

    /// <summary>
    /// Links the account's own governor ("Your player"), or clears it. Not verified: any ID nobody else holds can be
    /// linked. An ID another account holds is refused; its owner claims it with proof instead.
    /// </summary>
    [HttpPost("account/player")]
    [Audit("account.player")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Player(string? governorId, bool clear, CancellationToken ct)
    {
        var userId = visitor.UserId!.Value;
        if (clear)
        {
            await links.UnlinkAsync(userId, ct);
            return Redirect("/account?r=playercleared#acct-player");
        }

        // The same flow Home's first run uses: a stored copy proves the ID, else one read asks the game; "not found" refuses, anything else links.
        var outcome = await linkFlow.LinkAsync(userId, governorId, ct);
        return Redirect(
            outcome switch
            {
                LinkOutcome.Invalid => "/account?r=playerid#acct-player",
                LinkOutcome.NotFound => "/account?r=playernotfound#acct-player",
                LinkOutcome.HeldByOther => $"/account?r=playerheld&id={(IdParsing.TryParseGovernorId(governorId, out var held) ? held : governorId)}#acct-player",
                _ => "/account?r=player#acct-player",
            }
        );
    }

    // ---------------------------------------------------------------- claims --
    private static bool ClaimsOpen(Settings.SiteSettings s) => s.ClaimsEnabled && !string.IsNullOrWhiteSpace(s.ClaimContactGovernorId);

    /// <summary>The form for claiming an ID another account holds: a screenshot of the claimant's own Governor Profile.</summary>
    [HttpGet("account/claim")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    public async Task<IActionResult> Claim(string? id, string? e, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        if (!ClaimsOpen(s))
            return Redirect("/account?r=claimsoff#acct-player");
        if (!IdParsing.TryParseGovernorId(id, out var gid))
            return Redirect("/account?r=playerid#acct-player");
        var holder = await links.HolderOfAsync(gid, ct);
        if (holder is null)
            return Redirect("/account?r=claimfree#acct-player");
        if (holder == visitor.UserId)
            return Redirect("/account?r=player#acct-player");
        return View("Claim", new ClaimPageModel(gid, s.ClaimContactGovernorId!, s.ClaimScreenshotMaxKb, Whitelist(e, ClaimErrors)));
    }

    /// <summary>
    /// Files a claim. The holder keeps the ID until the owner approves; the claimant is then shown a code to send in an
    /// in-game mail to the owner's governor. An ID nobody holds any more is simply linked.
    /// </summary>
    [HttpPost("account/claim")]
    [Audit("account.claim")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(12 * 1024 * 1024)]
    [Diagnostics.RequestDeadline(Diagnostics.DeadlineKind.Long)] // a 12 MB upload over a slow link counts against the deadline
    public async Task<IActionResult> FileClaim(string? governorId, string? note, IFormFile? screenshot, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        if (!ClaimsOpen(s))
            return Redirect("/account?r=claimsoff#acct-player");
        if (!IdParsing.TryParseGovernorId(governorId, out var gid))
            return Redirect("/account?r=playerid#acct-player");
        var userId = visitor.UserId!.Value;
        var holder = await links.HolderOfAsync(gid, ct);
        if (holder == userId)
            return Redirect("/account?r=player#acct-player");
        if (holder is null)
        {
            if ((await mightPulse.GetPlayerAsync(gid, PlayerIncludes.Base, ct: ct)).Status == MightPulseStatus.NotFound)
                return Redirect("/account?r=playernotfound#acct-player");

            return Redirect(
                await links.LinkAsync(userId, gid, ct) == GovernorLinkResult.Linked
                    ? "/account?r=player#acct-player"
                    : $"/account/claim?id={gid}"
            );
        }

        string Back(string error) => $"/account/claim?id={gid}&e={error}";
        if (await claims.HasOpenAsync(userId, gid, ct))
            return Redirect(Back("duplicate"));
        if (await claims.OpenCountForAsync(userId, ct) >= s.ClaimMaxOpenPerAccount)
            return Redirect(Back("limit"));
        if (screenshot is not { Length: > 0 })
            return Redirect(Back("file"));
        if (screenshot.Length > s.ClaimScreenshotMaxKb * 1024L)
            return Redirect(Back("size"));

        byte[] bytes;
        await using (var stream = screenshot.OpenReadStream())
        using (var buffer = new MemoryStream())
        {
            await stream.CopyToAsync(buffer, ct);
            bytes = buffer.ToArray();
        }

        if (ClaimScreenshot.ContentTypeOf(bytes) is not { } type)
            return Redirect(Back("type"));

        var error = await claims.TryCreateAsync(gid, userId, holder, note, bytes, type, s.ClaimMaxOpenPerAccount, ct);
        return Redirect(error is null ? "/account?r=claimed#acct-claims" : Back(error));
    }

    [HttpPost("account/claim/{id:long}/withdraw")]
    [Audit("account.claim-withdraw")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> WithdrawClaim(long id, CancellationToken ct)
    {
        await claims.WithdrawAsync(id, visitor.UserId!.Value, ct);
        return Redirect("/account?r=withdrawn#acct-claims");
    }

    [HttpPost("account/delete")]
    [Audit("account.delete")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(CancellationToken ct)
    {
        try
        {
            await accounts.DeleteAsync(visitor.UserId!.Value, ct);
        }
        catch (OwnerProtectedException)
        {
            return Redirect("/account?r=owner");
        }

        await HttpContext.SignOutAsync(AuthSchemes.User);
        return Redirect("/");
    }

    // -------------------------------------------------------------- helpers --
    private IActionResult SignInFailed(string code) => Redirect($"/signin?error={code}");

    private string SafeReturnUrl(string? returnUrl) => Url.IsLocalUrl(returnUrl) ? returnUrl! : "/";

    private static string? Whitelist(string? value, string[] allowed) =>
        allowed.FirstOrDefault(a => string.Equals(a, value, StringComparison.Ordinal));

    private static string? KnownProvider(string? provider) =>
        AuthProviders.All.FirstOrDefault(p => string.Equals(p, provider, StringComparison.OrdinalIgnoreCase));

    private string? EnabledProvider(string? provider) => KnownProvider(provider) is { } p && providers.IsEnabled(p) ? p : null;

    private List<string> EnabledProviders() => providers.GetAll().Where(p => p.Enabled).Select(p => p.Provider).ToList();

    private static AuthenticationProperties ChallengeProperties(string provider, string returnUrl, long? linkUserId)
    {
        var props = new AuthenticationProperties { RedirectUri = CallbackPath };
        props.Items[ProviderItem] = provider;
        props.Items[ReturnUrlItem] = returnUrl;
        if (linkUserId is { } id)
            props.Items[LinkItem] = id.ToString(CultureInfo.InvariantCulture);
        return props;
    }
}
