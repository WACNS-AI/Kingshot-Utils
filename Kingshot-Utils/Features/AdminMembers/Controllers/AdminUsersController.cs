using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Plans;
using System.Globalization;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.AdminMembers;
using Kingshot_Utils.Features.ViewAs;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Features.AdminMembers.Controllers;

/// <summary>Owner-only user management: search, plan assignment, ban/unban, delete and ownership transfer.</summary>
[Route("admin/users")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminUsersController(
    AccountService accounts,
    UserDirectory directory,
    PlanService plans,
    CurrentVisitor visitor,
    TimeProvider time,
    ViewAsService viewAs,
    ISiteSettingsService settings,
    PasswordAccountService passwords,
    Kingshot_Utils.Admin.ManagerAccess managerAccess,
    GovernorLinkStore governorLinks,
    Kingshot_Utils.Features.Me.IGovernorVerification verification
) : Controller
{
    private static readonly string[] DoneCodes = ["banned", "unbanned", "planned", "planended", "deleted", "owner", "viewas-saved", "manager-saved", "manager-made", "manager-removed", "verified", "unverified", "pw-settings", "pw-revoked", "pw-removed", "me-saved"];
    private static readonly string[] ErrorCodes =
    [
        "owner",
        "manager-owner",
        "manager-banned",
        "missing",
        "date",
        "plan",
        "note",
        "confirm",
        "transfer",
        "deleteowner",
        "viewas-off",
        "viewas-full",
        "viewas-busy",
        "viewas-target",
        "viewas-rate",
        "viewas-locked",
        "viewas-password",
        "viewas-range",
        "me-range",
        "pw-email",
        "pw-name",
        "pw-taken",
        "pw-range",
        "pw-none",
        "pw-last",
        "pw-have",
        "verify-reason",
        "verify-nolink",
    ];

    public const string TransferWord = "TRANSFER";

    [HttpGet("")]
    public async Task<IActionResult> Index(string? q, int page, string? done, string? error, CancellationToken ct)
    {
        q = q?.Trim();
        if (q is { Length: > 100 })
            q = q[..100];
        var result = await directory.SearchAsync(q, page, ct);
        var allPlans = await plans.ListAsync(ct);
        var viewerIsOwnerAccount = visitor.UserId is { } id && await accounts.IsOwnerAsync(id, ct);
        return View(
            new AdminUsersPageModel(
                result,
                allPlans,
                q,
                Whitelist(done, DoneCodes),
                Whitelist(error, ErrorCodes),
                visitor.UserId,
                viewerIsOwnerAccount,
                time.GetUtcNow().UtcDateTime,
                await settings.GetAsync(ct),
                await managerAccess.GetSwitchesAsync(ct)
            )
        );
    }

    /// <summary>
    /// Starts "view as this user" (read-only, or full access while that setting is on). Needs the owner's password again; the
    /// password is checked by the same credential check and per-IP throttle as /admin/login. The password field is masked in the audit row.
    /// </summary>
    [HttpPost("{id:long}/view-as")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StartViewAs(
        long id,
        [FromForm] string? password,
        [FromForm] string? mode,
        [FromForm] string? q,
        [FromForm] int page,
        CancellationToken ct
    )
    {
        if (!ViewAsModes.TryParse(string.IsNullOrEmpty(mode) ? "readonly" : mode, out var chosen))
            return Back(q, page, error: "viewas-full");

        return await viewAs.StartAsync(HttpContext, id, chosen, password, ct) switch
        {
            ViewAsStartResult.Started => Redirect("/"),
            ViewAsStartResult.Disabled => Back(q, page, error: "viewas-off"),
            ViewAsStartResult.FullNotAllowed => Back(q, page, error: "viewas-full"),
            ViewAsStartResult.AlreadyViewing => Back(q, page, error: "viewas-busy"),
            ViewAsStartResult.TargetInvalid => Back(q, page, error: "viewas-target"),
            ViewAsStartResult.RateLimited => Back(q, page, error: "viewas-rate"),
            ViewAsStartResult.LockedOut => Back(q, page, error: "viewas-locked"),
            _ => Back(q, page, error: "viewas-password"),
        };
    }

    /// <summary>The four "view as user" switches and numbers (audited like every owner POST).</summary>
    [HttpPost("view-as-settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveViewAsSettings([FromForm] ViewAsSettingsForm form, CancellationToken ct)
    {
        if (!form.IsValid)
            return Back(null, 1, error: "viewas-range");

        var current = await settings.GetAsync(ct);
        await settings.SaveAsync(
            current with
            {
                ViewAsEnabled = form.ViewAsEnabled,
                ViewAsFullAccessEnabled = form.ViewAsFullAccessEnabled,
                ViewAsMinutes = form.ViewAsMinutes!.Value,
                ViewAsNotifyUser = form.ViewAsNotifyUser,
                ViewAsMaxStartsPerHour = form.ViewAsMaxStartsPerHour!.Value,
            },
            ct
        );
        return Back(null, 1, done: "viewas-saved");
    }

    /// <summary>The Me and verification settings: officer rank and methods, rank map, stale hours, cache, time zone, device hint, sweep (audited like every owner POST).</summary>
    [HttpPost("me-settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveMeSettings([FromForm] MeSettingsForm form, CancellationToken ct)
    {
        if (!form.IsValid)
            return Back(null, 1, error: "me-range");

        var current = await settings.GetAsync(ct);
        await settings.SaveAsync(
            current with
            {
                MeOfficerMinRank = form.MeOfficerMinRank!.Value,
                MeOfficerMethods = form.MethodsText,
                MeRankMap = (form.MeRankMap ?? "").Trim(),
                MeStaleHours = form.MeStaleHours!.Value,
                MeCacheSeconds = form.MeCacheSeconds!.Value,
                SensitiveShieldMaxAgeMinutes = form.SensitiveShieldMaxAgeMinutes ?? current.SensitiveShieldMaxAgeMinutes,
                SensitiveMaxFutureDays = form.SensitiveMaxFutureDays ?? current.SensitiveMaxFutureDays,
                MeDefaultTimeZone = form.MeDefaultTimeZone!.Trim(),
                MeDeviceHintEnabled = form.MeDeviceHintEnabled,
                MeSweepEnabled = form.MeSweepEnabled,
            },
            ct
        );
        return Back(null, 1, done: "me-saved");
    }

    /// <summary>The two manager-role switches (audited like every owner POST).</summary>
    [HttpPost("manager-settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveManagerSettings([FromForm] ManagerSettingsForm form, CancellationToken ct)
    {
        // Their own row, not the shared settings record: no other settings save can write them back.
        await managerAccess.SetSwitchesAsync(form.ManagerRoleEnabled, form.ManagerCanChange, ct);
        return Back(null, 1, done: "manager-saved");
    }

    /// <summary>Gives or takes the manager role. The owner cannot be made a manager. Owner only; the stamp rotates so open sessions follow.</summary>
    [HttpPost("{id:long}/manager")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetManager(long id, [FromForm] bool manager, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        AuditLog.Annotate(HttpContext, details: manager ? "make manager" : "remove manager");
        try
        {
            await accounts.SetManagerAsync(id, manager, ct);
            managerAccess.Forget(id);
        }
        catch (OwnerProtectedException)
        {
            return Back(q, page, error: "manager-owner");
        }
        catch (InvalidOperationException)
        {
            return Back(q, page, error: manager && await accounts.GetAsync(id, ct) is not null ? "manager-banned" : "missing");
        }

        return Back(q, page, done: manager ? "manager-made" : "manager-removed");
    }

    /// <summary>
    /// "Mark verified": the owner vouches for the account's linked player. The reason is required and travels in the audit entry with the
    /// posted form (the verification row has no reason column). Method <c>owner</c>.
    /// </summary>
    [HttpPost("{id:long}/verify")]
    [ValidateAntiForgeryToken]
    [Kingshot_Utils.Audit.Audit("verification.grant")]
    public async Task<IActionResult> Verify(long id, [FromForm] string? reason, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Back(q, page, error: "verify-reason");
        if (await governorLinks.GetAsync(id, ct) is not { } link)
            return Back(q, page, error: "verify-nolink");
        await verification.GrantAsync(id, link.GovernorId, Kingshot_Utils.Features.Me.VerificationMethods.Owner, null, ct);
        return Back(q, page, done: "verified");
    }

    /// <summary>"Remove verification" (reason <c>owner</c>); the owner's own reason is in the audit entry.</summary>
    [HttpPost("{id:long}/unverify")]
    [ValidateAntiForgeryToken]
    [Kingshot_Utils.Audit.Audit("verification.revoke")]
    public async Task<IActionResult> Unverify(long id, [FromForm] string? reason, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(reason))
            return Back(q, page, error: "verify-reason");
        if (await governorLinks.GetAsync(id, ct) is not { } link)
            return Back(q, page, error: "verify-nolink");
        await verification.RevokeAsync(id, link.GovernorId, Kingshot_Utils.Features.Me.VerificationRevokeReasons.Owner, ct);
        return Back(q, page, done: "unverified");
    }

    [HttpPost("{id:long}/ban")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Ban(long id, [FromForm] bool banned, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        try
        {
            await accounts.SetBannedAsync(id, banned, ct);
        }
        catch (OwnerProtectedException)
        {
            return Back(q, page, error: "owner");
        }

        return Back(q, page, done: banned ? "banned" : "unbanned");
    }

    [HttpPost("{id:long}/plan")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AssignPlan(
        long id,
        [FromForm] int planId,
        [FromForm] string? endDate,
        [FromForm] string? note,
        [FromForm] string? q,
        [FromForm] int page,
        CancellationToken ct
    )
    {
        DateTime? ends = null;
        if (!string.IsNullOrWhiteSpace(endDate))
        {
            // The picked date is the last day of the plan (UTC), so it ends at the start of the next day.
            if (!DateOnly.TryParseExact(endDate.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                return Back(q, page, error: "date");
            }

            if (date.Year > 2200)
            {
                return Back(q, page, error: "date");
            }

            ends = DateTime.SpecifyKind(date.AddDays(1).ToDateTime(TimeOnly.MinValue), DateTimeKind.Utc);
        }

        if (await accounts.GetAsync(id, ct) is null)
            return Back(q, page, error: "missing");

        try
        {
            await plans.AssignAsync(id, planId, ends, visitor.UserId, note, ct);
        }
        catch (PlanValidationException ex)
        {
            return Back(
                q,
                page,
                error: ex.Code switch
                {
                    "EndInPast" => "date",
                    "NoteLength" => "note",
                    _ => "plan",
                }
            );
        }

        return Back(q, page, done: "planned");
    }

    [HttpPost("{id:long}/plan/end")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EndPlan(long id, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        await plans.EndAsync(id, ct);
        return Back(q, page, done: "planended");
    }

    [HttpPost("{id:long}/delete")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(long id, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        try
        {
            await accounts.DeleteAsync(id, ct);
        }
        catch (OwnerProtectedException)
        {
            return Back(q, page, error: "deleteowner");
        }

        return Back(q, page, done: "deleted");
    }

    /// <summary>
    /// Moves ownership to another account. An owner account moves its own role; a break-glass visitor (Admin cookie, no owner role)
    /// moves it from the current owner, or assigns it when there is none. Needs the account name or <c>TRANSFER</c> typed as confirmation.
    /// </summary>
    [HttpPost("{id:long}/owner")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MakeOwner(
        long id,
        [FromForm] string? confirm,
        [FromForm] string? q,
        [FromForm] int page,
        CancellationToken ct
    )
    {
        var target = await accounts.GetAsync(id, ct);
        if (target is null || target.BannedUtc is not null)
            return Back(q, page, error: target is null ? "missing" : "transfer");

        confirm = confirm?.Trim();
        if (
            string.IsNullOrEmpty(confirm)
            || !(
                string.Equals(confirm, TransferWord, StringComparison.Ordinal)
                || string.Equals(confirm, target.DisplayName, StringComparison.OrdinalIgnoreCase)
            )
        )
        {
            return Back(q, page, error: "confirm");
        }

        var viewerOwns = visitor.UserId is { } me && await accounts.IsOwnerAsync(me, ct);
        // Break-glass means a live Admin-cookie identity. A stale owner session (role claim not yet expired) is neither that nor the owner.
        var hasAdminCookie = User.Identities.Any(i => i.IsAuthenticated && i.AuthenticationType == AdminAuth.Scheme);
        if (!viewerOwns && !hasAdminCookie)
            return Back(q, page, error: "transfer");
        try
        {
            if (await accounts.OwnerIdAsync(ct) is { } fromId)
            {
                if (viewerOwns && fromId != visitor.UserId)
                    return Back(q, page, error: "transfer"); // stale cookie: not the current owner any more
                await accounts.TransferOwnerAsync(fromId, id, ct);
            }
            else if (await accounts.ClaimOwnerAsync(id, ct) != ClaimOwnerResult.Claimed)
            {
                return Back(q, page, error: "transfer");
            }
        }
        catch (InvalidOperationException)
        {
            return Back(q, page, error: "transfer"); // self, banned, or the owner changed under us
        }

        // Re-issue the visitor's own site cookie so a role change (lost or gained) applies on the very next request.
        if (visitor.UserId is { } visitorId && await accounts.GetAsync(visitorId, ct) is { BannedUtc: null } fresh)
        {
            await UserSignIn.SignInAsync(HttpContext, fresh, time);
        }

        var stillOwner = hasAdminCookie || (visitor.UserId == id);
        return stillOwner ? Back(q, page, done: "owner") : Redirect("/account?r=transferred");
    }

    // ------------------------------------------------------- email sign-in --
    /// <summary>The "Email sign-in" switches and numbers (audited like every owner POST).</summary>
    [HttpPost("password-settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SavePasswordSettings([FromForm] PasswordSettingsForm form, CancellationToken ct)
    {
        if (!form.IsValid)
            return Back(null, 1, error: "pw-range");

        var current = await settings.GetAsync(ct);
        await settings.SaveAsync(
            current with
            {
                PasswordSigninEnabled = form.PasswordSigninEnabled,
                PasswordSignupEnabled = form.PasswordSignupEnabled,
                PasswordMinLength = form.PasswordMinLength!.Value,
                PasswordLockoutAttempts = form.PasswordLockoutAttempts!.Value,
                PasswordLockoutMinutes = form.PasswordLockoutMinutes!.Value,
                SetPasswordLinkHours = form.SetPasswordLinkHours!.Value,
            },
            ct
        );
        return Back(null, 1, done: "pw-settings");
    }

    /// <summary>
    /// Creates an account that signs in by email, with no password: the owner types a name and an email, and gets a one-time link
    /// to hand over. The only role is the ordinary user role; ownership moves only through the transfer. The audit row never holds the email.
    /// </summary>
    [HttpPost("create-account")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CreateAccount([FromForm] string? displayName, [FromForm] string? email, CancellationToken ct)
    {
        AuditLog.Annotate(HttpContext, details: "role=user");
        var result = await passwords.CreateAccountAsync(displayName, email, visitor.UserId, ct);
        if (result.Status != CreateAccountStatus.Created)
            return Back(null, 1, error: ErrorFor(result.Status));

        AuditLog.Annotate(HttpContext, outcome: "created", target: $"user={result.UserId}");
        return LinkPage(displayName!.Trim(), email!, result.Link!, created: true);
    }

    /// <summary>Gives an existing account an email sign-in and its first set-password link.</summary>
    [HttpPost("{id:long}/email-signin")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddEmailSignIn(long id, [FromForm] string? email, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        AuditLog.Annotate(HttpContext, details: "email sign-in added");
        var result = await passwords.AddEmailSignInAsync(id, email, visitor.UserId, ct);
        if (result.Status != CreateAccountStatus.Created)
            return Back(q, page, error: ErrorFor(result.Status));

        AuditLog.Annotate(HttpContext, outcome: "link-issued");
        var account = await accounts.GetAsync(id, ct);
        return LinkPage(account?.DisplayName ?? "", email!.Trim(), result.Link!, created: false);
    }

    /// <summary>Issues a new set-password link (the old one stops working). Shown once, on the response to this POST.</summary>
    [HttpPost("{id:long}/password-link")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> NewPasswordLink(long id, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        AuditLog.Annotate(HttpContext, details: "link issued");
        if (await passwords.IssueLinkAsync(id, visitor.UserId, ct) is not { } link)
            return Back(q, page, error: "pw-none");

        AuditLog.Annotate(HttpContext, outcome: "link-issued");
        var status = await passwords.GetStatusAsync(id, ct);
        var account = await accounts.GetAsync(id, ct);
        return LinkPage(account?.DisplayName ?? "", status?.Email ?? "", link, created: false);
    }

    [HttpPost("{id:long}/password-link/revoke")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RevokePasswordLink(long id, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        var count = await passwords.RevokeLinksAsync(id, ct);
        AuditLog.Annotate(HttpContext, outcome: count > 0 ? "revoked" : "none-open", details: $"links={count}");
        return Back(q, page, done: "pw-revoked");
    }

    /// <summary>Removes an account's email sign-in. Refused when it would leave the account no way to sign in.</summary>
    [HttpPost("{id:long}/password/remove")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemovePassword(long id, [FromForm] string? q, [FromForm] int page, CancellationToken ct)
    {
        AuditLog.Annotate(HttpContext, details: "removed");
        return await passwords.RemovePasswordAsync(id, ct) switch
        {
            RemovePasswordStatus.Removed => Back(q, page, done: "pw-removed"),
            RemovePasswordStatus.LastSignInMethod => Back(q, page, error: "pw-last"),
            _ => Back(q, page, error: "pw-none"),
        };
    }

    private static string ErrorFor(CreateAccountStatus status) =>
        status switch
        {
            CreateAccountStatus.InvalidEmail => "pw-email",
            CreateAccountStatus.InvalidName => "pw-name",
            CreateAccountStatus.EmailTaken => "pw-taken",
            CreateAccountStatus.AlreadyHasEmailSignIn => "pw-have",
            _ => "missing",
        };

    /// <summary>The page that shows a link once. It is the answer to the POST itself (no redirect, no query string) and is never stored.</summary>
    private ViewResult LinkPage(string displayName, string email, IssuedLink link, bool created)
    {
        Response.Headers.CacheControl = "no-store";
        Response.Headers["Referrer-Policy"] = "no-referrer";
        var url = $"{Request.Scheme}://{Request.Host}{Request.PathBase}/account/set-password/{link.Token}";
        return View("PasswordLink", new PasswordLinkModel(displayName, email, url, link.ExpiresUtc, created));
    }

    private IActionResult Back(string? q, int page, string? done = null, string? error = null)
    {
        var query = new List<string>();
        if (!string.IsNullOrWhiteSpace(q))
            query.Add("q=" + Uri.EscapeDataString(q.Trim()));
        if (page > 1)
            query.Add("page=" + page.ToString(CultureInfo.InvariantCulture));
        if (done is not null)
            query.Add("done=" + done);
        if (error is not null)
            query.Add("error=" + error);
        return Redirect("/admin/users" + (query.Count > 0 ? "?" + string.Join("&", query) : ""));
    }

    private static string? Whitelist(string? value, string[] allowed) =>
        allowed.FirstOrDefault(a => string.Equals(a, value, StringComparison.Ordinal));
}
