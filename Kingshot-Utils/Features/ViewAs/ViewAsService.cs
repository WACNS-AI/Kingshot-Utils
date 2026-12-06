using System.Globalization;
using System.Security.Claims;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authentication;

namespace Kingshot_Utils.Features.ViewAs;

public enum ViewAsStartResult
{
    Started,
    Disabled,
    FullNotAllowed,
    AlreadyViewing,
    TargetInvalid,
    RateLimited,
    LockedOut,
    WrongPassword,
}

/// <summary>
/// Starts, validates and ends the owner's "view as user" sessions. The ticket cookie is only honoured while its
/// <c>view_as_sessions</c> row is open, the owner still holds the admin cookie, and the target is still eligible.
/// </summary>
public sealed class ViewAsService(
    ViewAsStore store,
    ViewAsTicketCodec codec,
    AccountService accounts,
    ISiteSettingsService settings,
    AuditLog audit,
    AdminCredentialService credentials,
    LoginThrottle throttle,
    TimeProvider time,
    IHostEnvironment environment
)
{
    private static readonly TimeSpan StartWindow = TimeSpan.FromHours(1);

    /// <summary>How long the ticket cookie is kept after the ticket expires, so the expiry is seen, ended and audited by the server.</summary>
    public static readonly TimeSpan CookieGrace = TimeSpan.FromDays(1);

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    // ---------------------------------------------------------------------------------------------------- owner --

    /// <summary>
    /// The owner account behind the request, read from the site cookie's own identity (not the merged admin one): its id when that
    /// account holds the owner role, else null (the break-glass owner, who has only the admin cookie).
    /// </summary>
    public static long? OwnerAccountId(HttpContext context)
    {
        var site = context.User.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType == AuthSchemes.User);
        return site is not null
            && site.HasClaim(ClaimTypes.Role, Roles.Owner)
            && long.TryParse(site.FindFirst(ClaimTypes.NameIdentifier)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id
            : null;
    }

    /// <summary>The site account signed in on this request, owner or not (a non-owner account may hold the break-glass admin cookie): never a view target.</summary>
    private static long? SiteAccountId(HttpContext context)
    {
        var site = context.User.Identities.FirstOrDefault(i => i.IsAuthenticated && i.AuthenticationType == AuthSchemes.User);
        return long.TryParse(site?.FindFirst(ClaimTypes.NameIdentifier)?.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    /// <summary>True when the request carries a valid break-glass admin cookie (the merged principal only holds it for non-owner accounts).</summary>
    public static async Task<bool> HasAdminCookieAsync(HttpContext context)
    {
        if (context.User.Identities.Any(i => i.IsAuthenticated && i.AuthenticationType == AdminAuth.Scheme))
            return true;
        return context.Request.Cookies.ContainsKey(AdminAuth.CookieName)
            && await context.AuthenticateAsync(AdminAuth.Scheme) is { Succeeded: true };
    }

    // ---------------------------------------------------------------------------------------------------- start --

    /// <summary>
    /// Checks every condition in order and, only when all hold, opens a session and sets the cookie. The password is re-entered
    /// here (the owner's login password, through the same credential check and per-IP throttle as /admin/login).
    /// </summary>
    public async Task<ViewAsStartResult> StartAsync(HttpContext context, long targetId, ViewAsMode mode, string? password, CancellationToken ct)
    {
        var owner = OwnerAccountId(context);
        async Task<ViewAsStartResult> Refuse(ViewAsStartResult result, string outcome)
        {
            await audit.WriteForOwnerAsync(context, owner, "viewas.start", $"user={Id(targetId)}", $"mode={ViewAsModes.Key(mode)}", outcome);
            return result;
        }

        if (ViewAsState.Of(context) is not null)
            return await Refuse(ViewAsStartResult.AlreadyViewing, "already-viewing");

        var s = await settings.GetAsync(ct);
        if (!s.ViewAsEnabled)
            return await Refuse(ViewAsStartResult.Disabled, "disabled");
        if (mode == ViewAsMode.Full && !s.ViewAsFullAccessEnabled)
            return await Refuse(ViewAsStartResult.FullNotAllowed, "full-access-off");

        var target = await accounts.GetAsync(targetId, ct);
        if (target is null || target.BannedUtc is not null || target.Roles.Contains(Roles.Owner) || SiteAccountId(context) == targetId)
            return await Refuse(ViewAsStartResult.TargetInvalid, "target-invalid");

        var now = time.GetUtcNow();
        if (await store.StartedSinceAsync(now.UtcDateTime - StartWindow, ct) >= s.ViewAsMaxStartsPerHour)
            return await Refuse(ViewAsStartResult.RateLimited, "rate-limited");

        var key = context.Connection.RemoteIpAddress?.ToString() ?? "unknown";
        if (await throttle.IsLockedOutAsync(key, ct))
            return await Refuse(ViewAsStartResult.LockedOut, "locked-out");
        if (!await credentials.IsConfiguredAsync(ct) || !await credentials.VerifyAsync(password ?? "", ct))
        {
            await throttle.RecordFailureAsync(key, ct);
            return await Refuse(
                await throttle.IsLockedOutAsync(key, ct) ? ViewAsStartResult.LockedOut : ViewAsStartResult.WrongPassword,
                "wrong-password"
            );
        }

        await throttle.ResetAsync(key, ct);

        // The ticket is tied to the admin cookie. The password was just verified, which is what /admin/login proves, so an owner
        // who signed in through their account only gets the cookie now.
        if (!await HasAdminCookieAsync(context))
        {
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner"), new Claim(ClaimTypes.Role, Roles.Owner)], AdminAuth.Scheme);
            await context.SignInAsync(AdminAuth.Scheme, new ClaimsPrincipal(identity));
        }

        var session = new ViewAsSession(
            ViewAsStore.NewId(),
            owner,
            targetId,
            mode,
            now.UtcDateTime,
            now.UtcDateTime.AddMinutes(s.ViewAsMinutes),
            null,
            null
        );
        await store.StartAsync(session, ct);
        WriteCookie(context, session);
        await audit.WriteForOwnerAsync(
            context,
            owner,
            "viewas.start",
            $"user={Id(targetId)}",
            $"mode={ViewAsModes.Key(mode)} session={session.Id}",
            "ok"
        );
        return ViewAsStartResult.Started;
    }

    // ---------------------------------------------------------------------------------------------------- resolve --

    /// <summary>
    /// The valid session of this request, or null. Anything that makes the ticket unusable ends its row (when it was still open),
    /// deletes the cookie and is audited. Runs before the user is swapped, so it never resolves <see cref="CurrentVisitor"/>.
    /// </summary>
    public async Task<ViewAsState?> ResolveAsync(HttpContext context, CancellationToken ct)
    {
        if (!context.Request.Cookies.TryGetValue(ViewAsTicket.CookieName, out var raw))
            return null;

        var ticket = codec.Unprotect(raw);
        if (ticket is null)
        {
            DeleteCookie(context);
            return null;
        }

        var row = await store.GetAsync(ticket.Sid, ct);
        if (
            row is null
            || row.EndedUtc is not null // replayed after Stop, sign-out or expiry: nothing happens
            || row.TargetUserId != ticket.Target
            || row.OwnerUserId != ticket.Owner
            || ViewAsModes.Key(row.Mode) != ticket.Mode
        )
        {
            DeleteCookie(context);
            return null;
        }

        var now = time.GetUtcNow();
        var s = await settings.GetAsync(ct);
        UserAccount? target = null;
        string? end = null;
        if (now.UtcDateTime >= row.ExpiresUtc || now.ToUnixTimeSeconds() >= ticket.Expires)
            end = ViewAsEnd.Expired;
        else if (!await OwnerStillHereAsync(context, row))
            end = ViewAsEnd.OwnerSignedOut;
        else if (!s.ViewAsEnabled)
            end = ViewAsEnd.Disabled;
        else if (row.Mode == ViewAsMode.Full && !s.ViewAsFullAccessEnabled)
            end = ViewAsEnd.FullAccessOff;
        else
        {
            target = await accounts.GetAsync(row.TargetUserId, ct);
            if (target is null || target.BannedUtc is not null || target.Roles.Contains(Roles.Owner))
                end = ViewAsEnd.TargetIneligible;
        }

        if (end is not null)
        {
            await EndAsync(context, row, end, ct);
            return null;
        }

        return new ViewAsState(row, target!, UserSignIn.CreatePrincipal(target!));
    }

    /// <summary>The ticket belongs to this browser's owner: the admin cookie is there and, for an owner account, so is that account.</summary>
    private static async Task<bool> OwnerStillHereAsync(HttpContext context, ViewAsSession row)
    {
        if (!await HasAdminCookieAsync(context))
            return false;
        return row.OwnerUserId is null || OwnerAccountId(context) == row.OwnerUserId;
    }

    // ---------------------------------------------------------------------------------------------------- end --

    /// <summary>Stop: ends the viewing session of this request.</summary>
    public Task StopAsync(HttpContext context, CancellationToken ct) =>
        ViewAsState.Of(context) is { } state ? EndAsync(context, state.Session, ViewAsEnd.Stopped, ct) : Task.CompletedTask;

    /// <summary>Sign-out of the owner (site or admin): every open session of that owner ends, whichever browser holds its cookie.</summary>
    public async Task EndAllForSignOutAsync(HttpContext context, CancellationToken ct)
    {
        // Only an owner ends owner sessions: /signout also serves ordinary users and anonymous visitors, who must not be able to
        // cut an owner's view short. Break-glass rows (no owner id) belong to whoever holds the admin cookie; account rows to that
        // owner account only.
        var owner = OwnerAccountId(context);
        var nowUtc = time.GetUtcNow().UtcDateTime;
        var ended = new List<string>();
        if (await HasAdminCookieAsync(context))
            ended.AddRange(await store.EndOpenForOwnerAsync(null, ViewAsEnd.OwnerSignedOut, nowUtc, ct));
        if (owner is not null)
            ended.AddRange(await store.EndOpenForOwnerAsync(owner, ViewAsEnd.OwnerSignedOut, nowUtc, ct));
        foreach (var id in ended)
            await audit.WriteForOwnerAsync(context, owner, "viewas.end", null, $"session={id}", ViewAsEnd.OwnerSignedOut);
        if (context.Request.Cookies.ContainsKey(ViewAsTicket.CookieName))
            DeleteCookie(context);
    }

    private async Task EndAsync(HttpContext context, ViewAsSession row, string reason, CancellationToken ct)
    {
        if (await store.EndAsync(row.Id, reason, time.GetUtcNow().UtcDateTime, ct))
        {
            await audit.WriteForOwnerAsync(
                context,
                row.OwnerUserId,
                reason switch
                {
                    ViewAsEnd.Stopped => "viewas.stop",
                    ViewAsEnd.Expired => "viewas.expire",
                    _ => "viewas.end",
                },
                $"user={Id(row.TargetUserId)}",
                $"mode={ViewAsModes.Key(row.Mode)} session={row.Id}",
                reason
            );
        }

        DeleteCookie(context);
        if (reason is ViewAsEnd.Expired or ViewAsEnd.TargetIneligible or ViewAsEnd.Disabled or ViewAsEnd.FullAccessOff)
            NoteEnded(context, reason);
    }

    /// <summary>A GET shows the "your view ended" notice at once; any other request leaves it for the next page in a one-request cookie.</summary>
    private void NoteEnded(HttpContext context, string reason)
    {
        if (HttpMethods.IsGet(context.Request.Method))
        {
            context.Items[ViewAsState.EndedItemKey] = reason;
            return;
        }

        context.Response.Cookies.Append(ViewAsTicket.EndedCookieName, reason, CookieOptions(context, TimeSpan.FromMinutes(5)));
    }

    /// <summary>Moves a pending one-request "ended" cookie into the request, so the layout shows it once.</summary>
    public static void TakeEndedNotice(HttpContext context)
    {
        if (!context.Request.Cookies.TryGetValue(ViewAsTicket.EndedCookieName, out var reason))
            return;
        context.Response.Cookies.Delete(ViewAsTicket.EndedCookieName, new CookieOptions { Path = "/" });
        if (reason is ViewAsEnd.Expired or ViewAsEnd.TargetIneligible or ViewAsEnd.Disabled or ViewAsEnd.FullAccessOff)
            context.Items[ViewAsState.EndedItemKey] = reason;
    }

    // ---------------------------------------------------------------------------------------------------- audit --

    /// <summary>One row for a request served (or refused) while viewing.</summary>
    public Task AuditRequestAsync(HttpContext context, ViewAsState state, string action, string? outcome = null)
    {
        var request = context.Request;
        var write = !HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method);
        return audit.WriteAsync(
            context,
            action,
            $"user={Id(state.Target.Id)}",
            $"{request.Method} {request.Path.Value} mode={ViewAsModes.Key(state.Session.Mode)} session={state.Session.Id}",
            outcome ?? (write ? "write" : "view")
        );
    }

    // ---------------------------------------------------------------------------------------------------- cookie --

    private CookieOptions CookieOptions(HttpContext context, TimeSpan? maxAge = null, DateTimeOffset? expires = null) =>
        new()
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = !environment.IsDevelopment() || context.Request.IsHttps,
            Path = "/",
            IsEssential = true,
            MaxAge = maxAge,
            Expires = expires,
        };

    private void WriteCookie(HttpContext context, ViewAsSession session)
    {
        var ticket = new ViewAsTicket(
            session.Id,
            session.OwnerUserId,
            session.TargetUserId,
            ViewAsModes.Key(session.Mode),
            new DateTimeOffset(session.StartedUtc, TimeSpan.Zero).ToUnixTimeSeconds(),
            new DateTimeOffset(session.ExpiresUtc, TimeSpan.Zero).ToUnixTimeSeconds()
        );
        // The cookie outlives the ticket by a grace period on purpose. The server decides expiry (ticket and row); if the browser
        // dropped the cookie at the same instant, the server would never see the expired ticket again: no viewas.expire row, the
        // session row left open, and no "your view ended" notice. A cookie past its ticket is worth nothing.
        context.Response.Cookies.Append(
            ViewAsTicket.CookieName,
            codec.Protect(ticket),
            CookieOptions(context, expires: new DateTimeOffset(session.ExpiresUtc, TimeSpan.Zero) + CookieGrace)
        );
    }

    private void DeleteCookie(HttpContext context) =>
        context.Response.Cookies.Delete(ViewAsTicket.CookieName, CookieOptions(context));
}
