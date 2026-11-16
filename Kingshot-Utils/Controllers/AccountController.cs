using System.Globalization;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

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
    GovernorLinkStore links
) : Controller
{
    private const string ProviderItem = "provider";
    private const string ReturnUrlItem = "returnUrl";
    private const string LinkItem = ProviderSignInEvents.LinkItem;
    private const string CallbackPath = "/signin/callback";

    private static readonly string[] SignInErrors = ["denied", "failed", "banned"];
    private static readonly string[] AccountDone = ["linked", "unlinked", "primary", "already", "transferred", "home", "homecleared", "player", "playercleared"];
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
    ];

    // -------------------------------------------------------------- sign in --
    [HttpGet("signin")]
    public IActionResult SignInPage(string? returnUrl, string? error)
    {
        var safe = SafeReturnUrl(returnUrl);
        if (visitor.UserId is not null)
        {
            return LocalRedirect(safe);
        }

        return View("SignIn", new SignInModel(EnabledProviders(), safe, Whitelist(error, SignInErrors)));
    }

    [HttpPost("signin/{provider}")]
    [ValidateAntiForgeryToken]
    public IActionResult StartSignIn(string provider, [FromForm] string? returnUrl)
    {
        if (EnabledProvider(provider) is not { } name)
            return NotFound();
        return Challenge(ChallengeProperties(name, SafeReturnUrl(returnUrl), null), name);
    }

    [HttpGet("signin/callback")]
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
        return LocalRedirect(returnUrl);
    }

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
    [Audit("auth.signout")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SignOutUser()
    {
        await HttpContext.SignOutAsync(AuthSchemes.User);
        await HttpContext.SignOutAsync(Kingshot_Utils.Admin.AdminAuth.Scheme); // "Sign out" means out of both cookies
        return Redirect("/");
    }

    // -------------------------------------------------------------- account --
    [HttpGet("account")]
    [Authorize(AuthenticationSchemes = AuthSchemes.User)]
    public async Task<IActionResult> Index(string? r, CancellationToken ct)
    {
        var user = await accounts.GetAsync(visitor.UserId!.Value, ct);
        if (user is null)
        {
            await HttpContext.SignOutAsync(AuthSchemes.User);
            return Redirect("/signin");
        }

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
                (await settings.GetAsync(ct)).HomeKingdomId,
                await links.GetAsync(user.Id, ct)
            )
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

        return Redirect(await accounts.UnlinkAsync(userId, name, ct) ? "/account?r=unlinked" : "/account?r=lastlogin");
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

        if (!IdParsing.TryParseGovernorId(governorId, out var gid))
            return Redirect("/account?r=playerid#acct-player");

        var holder = await links.HolderOfAsync(gid, ct);
        if (holder is not null && holder != userId)
            return Redirect($"/account?r=playerheld&id={gid}#acct-player");

        // The ID must exist in the game. When the API cannot answer, the link is saved anyway (it proves nothing either way).
        if ((await mightPulse.GetPlayerAsync(gid, PlayerIncludes.Base, ct: ct)).Status == MightPulseStatus.NotFound)
            return Redirect("/account?r=playernotfound#acct-player");

        return Redirect(
            await links.LinkAsync(userId, gid, ct) == GovernorLinkResult.Linked
                ? "/account?r=player#acct-player"
                : $"/account?r=playerheld&id={gid}#acct-player"
        );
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

public sealed record SignInModel(IReadOnlyList<string> Providers, string ReturnUrl, string? Error);

public sealed record EmailInUseModel(string Attempted, IReadOnlyList<string> ExistingProviders, IReadOnlyList<string> EnabledProviders);

public sealed record AccountModel(
    UserAccount User,
    IReadOnlyList<string> AddableProviders,
    string? Done,
    string? Error,
    Plan Plan,
    DateTime? PlanEndsUtc,
    (int Kid, string? Tag)? Home = null,
    int? SiteHomeKid = null,
    GovernorLink? Player = null
);
