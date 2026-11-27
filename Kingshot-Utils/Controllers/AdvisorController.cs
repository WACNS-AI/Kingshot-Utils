using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Events;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Access;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

public sealed record AdvisorPage(AdvisorAccount Account, AdvisorPlan Plan, CalendarItem? AllianceEvent, AdvisorKingdomEvent? KingdomEvent);

[Authorize(AuthenticationSchemes = AuthSchemes.User)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("advisor")]
public sealed class AdvisorController(
    IMySqlDb db, CurrentVisitor visitor, UserHomeStore home, GameCalendarService calendar, TimeProvider time,
    GovernorLinkStore links, IMightPulseClient mightPulse, RefreshService refresh, IAccessService access, BrowseOtherGate browse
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

    [HttpPost, ValidateAntiForgeryToken, EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
    public async Task<IActionResult> Save([Bind(Prefix = "Account")] AdvisorAccount account, bool refreshProfile, CancellationToken ct)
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

        if (refreshProfile)
        {
            var requestedId = account.GovernorId;
            if (string.IsNullOrWhiteSpace(requestedId))
                requestedId = (await links.GetAsync(userId, ct))?.GovernorId;
            if (!IdParsing.TryParseGovernorId(requestedId, out var governorId))
            {
                ModelState.AddModelError("Account.GovernorId", "Enter a valid in-game Governor ID to refresh.");
                return await Render(account, ct);
            }

            account.GovernorId = governorId;
            var outcome = await refresh.RefreshWithOutcomeAsync(new PlayerResource(governorId, PlayerIdType.GovernorId), ct);
            var result = await mightPulse.GetPlayerAsync(governorId, PlayerIncludes.All, ct: ct);
            if (AdvisorImport.CurrentProfile(result, outcome.Outcome) is { } profile)
            {
                AdvisorImport.Apply(account, profile);
                TempData["AdvisorRefresh"] = "Saved your entries and filled the available MightPulse fields.";
            }
            else
            {
                TempData["AdvisorRefresh"] = outcome.Outcome == RefreshService.ApiPending || result.UpdateQueued || result.Value?.Fresh == false
                    ? "Saved your entries. MightPulse is still updating this governor. Try again shortly."
                    : "Saved your entries. MightPulse did not return a current profile.";
            }
        }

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
        var result = await mightPulse.GetPlayerAsync(linked.GovernorId, PlayerIncludes.All, ct: ct);
        if (result.IsOk && result.Value is { } profile)
            AdvisorImport.Apply(account, profile);

        return account;
    }

    private async Task<IActionResult> Render(AdvisorAccount account, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        CalendarItem? next = null;
        if (await access.CanAsync(EventFeatures.Calendar, ct))
        {
            var events = await calendar.GetAsync(CultureInfo.CurrentUICulture, ct);
            next = events.Items.FirstOrDefault(item => item.StartsUtc >= now.UtcDateTime);
        }
        AdvisorKingdomEvent? kingdomEvent = null;
        if (account.Kingdom is > 0 and <= 100_000 and var kingdom && await browse.BlockedAsync(kingdom, ct) is null)
        {
            var feed = await mightPulse.GetEventsAsync(kingdom, ct: ct);
            if (feed.IsOk && feed.Value is { } value)
                kingdomEvent = AdvisorKingdomEvent.Next(value, now, feed.IsStale);
        }

        return View("Index", new AdvisorPage(account, AdvisorPlan.Build(account, now, kingdomEvent), next, kingdomEvent));
    }
}
