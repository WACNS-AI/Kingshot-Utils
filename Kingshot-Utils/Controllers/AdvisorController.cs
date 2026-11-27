using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Events;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.MightPulse;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

public sealed record AdvisorPage(AdvisorAccount Account, AdvisorPlan Plan, CalendarItem? AllianceEvent, DateTimeOffset Now);

[Authorize(AuthenticationSchemes = AuthSchemes.User)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("advisor")]
public sealed class AdvisorController(
    IMySqlDb db, CurrentVisitor visitor, UserHomeStore home, GameCalendarService calendar, TimeProvider time,
    GovernorLinkStore links, IMightPulseClient mightPulse
) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Forbid(AuthSchemes.User);

        var json = await db.ExecuteScalarAsync<string>(
            "SELECT account_json FROM advisor_accounts WHERE user_id = @userId", new { userId }, ct
        );
        var account = json is null
            ? await Prefill(userId, ct)
            : JsonSerializer.Deserialize<AdvisorAccount>(json)!;

        return await Render(account, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([Bind(Prefix = "Account")] AdvisorAccount account, CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Forbid(AuthSchemes.User);

        if (account.Troops.Length != 11 || account.Troops.Any(tier => tier is null))
        {
            ModelState.AddModelError("Account.Troops", "Enter troops in the eleven tier rows.");
            account.Troops = new AdvisorAccount().Troops;
        }

        if (account.EventEndUtc is { } end && (account.EventStartUtc is not { } start || end <= start))
            ModelState.AddModelError("Account.EventEndUtc", "The event end must come after its start.");

        if (!ModelState.IsValid)
            return await Render(account, ct);

        var json = JsonSerializer.Serialize(account);
        await db.ExecuteAsync(
            """
            INSERT INTO advisor_accounts (user_id, account_json) VALUES (@userId, @json)
            ON DUPLICATE KEY UPDATE account_json = @json
            """,
            new { userId, json },
            ct
        );
        return RedirectToAction(nameof(Index));
    }

    private async Task<AdvisorAccount> Prefill(long userId, CancellationToken ct)
    {
        var account = new AdvisorAccount { Kingdom = (await home.GetAsync(userId, ct))?.Kid };
        if (await links.GetAsync(userId, ct) is not { } linked)
            return account;

        account.GovernorId = linked.GovernorId;
        var result = await mightPulse.GetPlayerAsync(linked.GovernorId, PlayerIncludes.Base, ct: ct);
        if (result.Value is { } profile)
        {
            account.GovernorName = profile.NickName;
            account.Power = profile.Power;
            account.TownCenter = profile.TownCenterLevel;
            if (profile.Kid is > 0 and <= 100_000 and var kingdom)
                account.Kingdom = (int)kingdom;
        }

        return account;
    }

    private async Task<IActionResult> Render(AdvisorAccount account, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var events = await calendar.GetAsync(CultureInfo.CurrentUICulture, ct);
        var next = events.Items.FirstOrDefault(item => item.StartsUtc >= now.UtcDateTime);
        return View("Index", new AdvisorPage(account, AdvisorPlan.Build(account, now), next, now));
    }
}
