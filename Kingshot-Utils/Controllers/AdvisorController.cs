using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Events;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Privacy;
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
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
public sealed class AdvisorController(
    IMySqlDb db, CurrentVisitor visitor, UserHomeStore home, GameCalendarService calendar, TimeProvider time,
    GovernorLinkStore links, IMightPulseClient mightPulse, RefreshService refresh, IAccessService access, BrowseOtherGate browse, PlayerRemovals removals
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
    [Diagnostics.RequestDeadline(Diagnostics.DeadlineKind.Long)] // "refresh my profile" waits for the game API; the attribute goes away when refresh moves off the request (a later stage)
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
            if (await MayImportAsync(governorId, ct))
            {
                var outcome = await refresh.RefreshWithOutcomeAsync(new PlayerResource(governorId, PlayerIdType.GovernorId), ct);
                var result = await mightPulse.GetPlayerAsync(governorId, PlayerIncludes.All, ct: ct);
                if (AdvisorImport.CurrentProfile(result, outcome.Outcome) is { } profile)
                {
                    await ApplyVisibleProfileAsync(account, profile, ct);
                    TempData["AdvisorRefresh"] = "Saved your entries and filled the available MightPulse fields.";
                }
                else
                {
                    TempData["AdvisorRefresh"] = outcome.Outcome == RefreshService.ApiPending || result.UpdateQueued || result.Value?.Fresh == false
                        ? "Saved your entries. MightPulse is still updating this governor. Try again shortly."
                        : "Saved your entries. MightPulse did not return a current profile.";
                }
            }
            else
            {
                TempData["AdvisorRefresh"] = "Saved your entries. This governor profile is unavailable for import.";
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
        if (!await MayImportAsync(linked.GovernorId, ct))
            return account;

        // Opening the page uses what is stored: it never waits on, or starts, a fetch. "Refresh my profile" is the way to ask for one.
        MightPulseResult<PlayerDto> result;
        using (StoredOnly.Use())
            result = await mightPulse.GetPlayerAsync(linked.GovernorId, PlayerIncludes.All, ct: ct);
        if (result.IsOk && result.Value is { } profile)
            await ApplyVisibleProfileAsync(account, profile, ct);

        return account;
    }

    private async Task<bool> MayImportAsync(string governorId, CancellationToken ct) =>
        await access.CanAsync("player.lookup", ct) && !await removals.IsRemovedAsync(governorId, governorId, ct);

    private async Task ApplyVisibleProfileAsync(AdvisorAccount account, PlayerDto profile, CancellationToken ct)
    {
        if (!await access.CanAsync("player.location", ct) && profile.Player is { } player)
            profile = profile with { Player = player with { X = null, Y = null } };

        if (!await access.CanAsync("player.heroes-gear", ct))
            profile = profile with { Heroes = null, GovGear = null };

        AdvisorImport.Apply(account, profile);
    }

    private async Task RestrictProfileAsync(AdvisorAccount account, CancellationToken ct)
    {
        var hidden = IdParsing.TryParseGovernorId(account.GovernorId, out var governorId) && !await MayImportAsync(governorId, ct);
        if (hidden)
        {
            // Legacy advisor snapshots mix imported fields with editable inputs. Suppress all fields the import could fill.
            account.GovernorName = null;
            account.Power = null;
            account.Kills = null;
            account.Vip = null;
            account.TownCenter = null;
            account.Kingdom = null;
            account.PreferredLanguage = null;
            account.GovernorOffice = null;
            account.AllianceTag = null;
            account.AllianceName = null;
            account.AllianceRank = null;
            account.PowerRank = null;
            account.KillsRank = null;
            account.TownCenterRank = null;
            account.MysticTrialsStage = null;
            account.MigrantScore = null;
            RemoveAttemptedValues(
                nameof(account.GovernorName), nameof(account.Power), nameof(account.Kills),
                nameof(account.Vip), nameof(account.TownCenter), nameof(account.Kingdom),
                nameof(account.PreferredLanguage), nameof(account.GovernorOffice), nameof(account.AllianceTag),
                nameof(account.AllianceName), nameof(account.AllianceRank), nameof(account.PowerRank),
                nameof(account.KillsRank), nameof(account.TownCenterRank), nameof(account.MysticTrialsStage),
                nameof(account.MigrantScore)
            );
        }

        if (hidden || !await access.CanAsync("player.location", ct))
        {
            account.MapX = null;
            account.MapY = null;
            RemoveAttemptedValues(nameof(account.MapX), nameof(account.MapY));
        }

        if (hidden || !await access.CanAsync("player.heroes-gear", ct))
        {
            account.TrackedHeroes = null;
            account.TrackedGovernorGear = null;
            RemoveAttemptedValues(nameof(account.TrackedHeroes), nameof(account.TrackedGovernorGear));
        }
    }

    private void RemoveAttemptedValues(params string[] fields)
    {
        foreach (var field in fields)
            ModelState.Remove("Account." + field);
    }

    private async Task<IActionResult> Render(AdvisorAccount account, CancellationToken ct)
    {
        await RestrictProfileAsync(account, ct);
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
            MightPulseResult<KingdomEventsDto> feed;
            using (StoredOnly.Use())
                feed = await mightPulse.GetEventsAsync(kingdom, ct: ct);
            if (feed.IsOk && feed.Value is { } value)
                kingdomEvent = AdvisorKingdomEvent.Next(value, now, feed.IsStale);
        }

        return View("Index", new AdvisorPage(account, AdvisorPlan.Build(account, now, kingdomEvent), next, kingdomEvent));
    }
}
