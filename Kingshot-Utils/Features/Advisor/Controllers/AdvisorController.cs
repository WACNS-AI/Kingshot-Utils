using Kingshot_Utils.Features.Privacy;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Advisor;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.Access;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Advisor.Controllers;

[Authorize(AuthenticationSchemes = AuthSchemes.User)]
[RequireFeature(AdvisorFeatures.Use)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Route("advisor")]
[EnableRateLimiting(LiveApiRateLimiting.PolicyName)]
[ListsPlayers(PrivacySurface.Profile)]
public sealed class AdvisorController(
    AdvisorAccountStore accounts, CurrentVisitor visitor, UserHomeStore home, GameCalendarService calendar, TimeProvider time,
    GovernorLinkStore links, IMightPulseClient mightPulse, RefreshService refresh, IAccessService access, BrowseOtherGate browse, Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy,
    IStringLocalizer<SharedResource> l, Kingshot_Utils.GameData.IGameData gameData, Kingshot_Utils.Settings.ISettings settings,
    Kingshot_Utils.Features.Sensitive.ISensitiveData sensitive
) : Controller
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (visitor.UserId is not { } userId)
            return Forbid(AuthSchemes.User);

        var json = await accounts.GetJsonAsync(userId, ct);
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

        LocalizeBindingErrors();
        if (account.Troops.Length != 11 || account.Troops.Any(tier => tier is null))
        {
            ModelState.AddModelError("Account.Troops", l["Advisor.Error.Troops"]);
            account.Troops = new AdvisorAccount().Troops;
        }

        if (account.EventEndUtc is { } end && (account.EventStartUtc is not { } start || end <= start))
            ModelState.AddModelError("Account.EventEndUtc", l["Advisor.Error.EventEnd"]);

        if (!ModelState.IsValid)
            return await Render(account, ct);

        if (refreshProfile)
        {
            var requestedId = account.GovernorId;
            if (string.IsNullOrWhiteSpace(requestedId))
                requestedId = (await links.GetAsync(userId, ct))?.GovernorId;
            if (!IdParsing.TryParseGovernorId(requestedId, out var governorId))
            {
                ModelState.AddModelError("Account.GovernorId", l["Advisor.Error.GovernorId"]);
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
                    TempData["AdvisorRefresh"] = l["Advisor.Refresh.Filled"].Value;
                }
                else
                {
                    TempData["AdvisorRefresh"] = outcome.Outcome == RefreshService.ApiPending || result.UpdateQueued || result.Value?.Fresh == false
                        ? l["Advisor.Refresh.Updating"].Value
                        : l["Advisor.Refresh.NoProfile"].Value;
                }
            }
            else
            {
                TempData["AdvisorRefresh"] = l["Advisor.Refresh.Unavailable"].Value;
            }
        }

        var json = JsonSerializer.Serialize(account);
        await accounts.SaveJsonAsync(userId, json, ct);
        return RedirectToAction(nameof(Index));
    }

    /// <summary>
    /// The framework's own messages for a value that does not fit (a word in a number box, a number out of range) are English
    /// sentences naming the property. Each is replaced with the reader's-language message for the field's rule: the range or
    /// the length from the field's attribute, or a plain "check this value".
    /// </summary>
    private void LocalizeBindingErrors()
    {
        foreach (var (key, entry) in ModelState)
        {
            if (entry.Errors.Count == 0)
                continue;
            var message = AdvisorFieldRule(key) switch
            {
                RangeAttribute range => l["Advisor.Error.Range", Shown(range.Minimum), Shown(range.Maximum)].Value,
                StringLengthAttribute length => l["Advisor.Error.Length", length.MaximumLength].Value,
                _ => l["Advisor.Error.Check"].Value,
            };
            entry.Errors.Clear();
            entry.Errors.Add(message);
        }

        static string Shown(object bound) =>
            Convert.ToDecimal(bound, CultureInfo.InvariantCulture).ToString("N0", Localization.NumberHtmlExtensions.DisplayFormat());
    }

    /// <summary>The range or length rule on the field a model-state key names ("Account.Promotion.Count", "Account.Troops[3].Archers").</summary>
    private static ValidationAttribute? AdvisorFieldRule(string key)
    {
        if (!key.StartsWith("Account.", StringComparison.Ordinal))
            return null;
        var type = typeof(AdvisorAccount);
        PropertyInfo? property = null;
        foreach (var part in key["Account.".Length..].Split('.'))
        {
            var bracket = part.IndexOf('[', StringComparison.Ordinal);
            property = type.GetProperty(bracket < 0 ? part : part[..bracket]);
            if (property is null)
                return null;
            type = property.PropertyType.IsArray ? property.PropertyType.GetElementType()! : property.PropertyType;
            type = Nullable.GetUnderlyingType(type) ?? type;
        }
        return property?.GetCustomAttributes<ValidationAttribute>().FirstOrDefault(a => a is RangeAttribute or StringLengthAttribute);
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
        await access.CanAsync("player.lookup", ct) && !await privacy.IsOptedOutAsync(governorId, governorId, ct);

    private async Task ApplyVisibleProfileAsync(AdvisorAccount account, PlayerDto profile, CancellationToken ct)
    {
        // Location and shield or burn go through ISensitiveData; the Advisor imports no shield data, so it never keeps it.
        profile = sensitive.Redact(profile, (await sensitive.GrantsAsync("player.shield-burn", ct)) with { ShieldBurn = false });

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

        if (hidden || !(await sensitive.GrantsAsync("player.shield-burn", ct)).Location)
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

        return View("Index", new AdvisorPage(account, AdvisorPlan.Build(account, now, await AdvisorGameData.LoadAsync(gameData, await settings.GetAsync(Kingshot_Utils.GameData.GameDataSettings.KvkPrepDays, ct), ct), kingdomEvent), next, kingdomEvent));
    }
}
