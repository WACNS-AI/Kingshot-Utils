using System.Globalization;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Admin;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>Owner-only user management: search, plan assignment, ban/unban, delete and ownership transfer.</summary>
[Route("admin/users")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminUsersController(
    AccountService accounts,
    UserDirectory directory,
    PlanService plans,
    CurrentVisitor visitor,
    TimeProvider time
) : Controller
{
    private static readonly string[] DoneCodes = ["banned", "unbanned", "planned", "planended", "deleted", "owner"];
    private static readonly string[] ErrorCodes = ["owner", "missing", "date", "plan", "note", "confirm", "transfer", "deleteowner"];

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
                time.GetUtcNow().UtcDateTime
            )
        );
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

public sealed record AdminUsersPageModel(
    UserPage Users,
    IReadOnlyList<Plan> Plans,
    string? Query,
    string? Done,
    string? Error,
    long? ViewerUserId,
    bool ViewerIsOwnerAccount,
    DateTime NowUtc
);
