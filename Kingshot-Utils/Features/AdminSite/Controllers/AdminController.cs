using System.Security.Claims;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Data;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Localization;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Models;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MySqlConnector;

namespace Kingshot_Utils.Features.AdminSite.Controllers;

[Route("admin")]
[Authorize(Policy = AdminAuth.StaffPolicy)]
public sealed class AdminController(
    AdminCredentialService credentials,
    LoginThrottle throttle,
    ISiteSettingsService settingsService,
    IMightPulseClient mightPulse,
    MightPulseCache cache,
    AdminStatusService statusService,
    IMySqlDb db,
    AccountService accounts,
    CurrentVisitor visitor,
    TimeProvider time,
    BackupGate backupGate,
    IBackupExport backupExport
) : Controller
{
    private static readonly string[] DoneCodes = ["saved", "cache", "cached-on", "cached-off", "password", "backup-busy", "checking"];
    private static readonly char[] CultureSeparators = [',', ';', ' ', '\n', '\r', '\t'];

    private string ClientKey => HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";

    // ---------------------------------------------------------------- helpers --
    private static string? Whitelist(string? value, string[] allowed) =>
        allowed.FirstOrDefault(a => string.Equals(a, value, StringComparison.Ordinal));

    private static MightPulseStatus? ParseConnection(string? conn) =>
        Enum.TryParse<MightPulseStatus>(conn, out var s) && Enum.IsDefined(s) ? s : null;

    private static bool InRange(int value, int min, int max) => value >= min && value <= max;

    // No page calls the usage endpoint while it renders: usage shown is the last finished check (see ApiKeyUsageService).
    private async Task<AdminPageModel> PageAsync(
        AdminTab tab,
        SiteSettings settings,
        SettingsForm form,
        IReadOnlyList<string> errors,
        string? done,
        MightPulseStatus? connection,
        CancellationToken ct,
        HomeFeedForm? homeFeed = null
    ) => new(tab, settings, form, tab == AdminTab.Status ? await statusService.GetAsync(ct) : null, errors, done, connection, HomeFeed: homeFeed ?? HomeFeedForm.From(settings));

    private static RedirectResult RedirectToTab(AdminTab tab, string? done = null, MightPulseStatus? conn = null)
    {
        var query = new List<string>();
        if (done is not null)
            query.Add("done=" + done);
        if (conn is { } c)
            query.Add("conn=" + c);
        return new($"/admin/{tab.ToString().ToLowerInvariant()}" + (query.Count == 0 ? "" : "?" + string.Join('&', query)));
    }

    // ---------------------------------------------------------------- pages --
    [HttpGet("settings")]
    public async Task<IActionResult> Settings(string? done, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        return View(
            "Settings",
            await PageAsync(AdminTab.Settings, settings, SettingsForm.From(settings), [], Whitelist(done, DoneCodes), null, ct)
        );
    }

    [HttpGet("controls")]
    public async Task<IActionResult> Controls(string? done, string? conn, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        return View(
            "Controls",
            await PageAsync(AdminTab.Controls, settings, SettingsForm.From(settings), [], Whitelist(done, DoneCodes), ParseConnection(conn), ct)
        );
    }

    [HttpGet("status")]
    public async Task<IActionResult> Status(string? done, [FromQuery(Name = "keys")] int? keysPage, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        var model = await PageAsync(AdminTab.Status, settings, SettingsForm.From(settings), [], Whitelist(done, DoneCodes), null, ct);

        // The key list is paged like every other long list: a stale or out-of-range page clamps to the last one.
        var all = model.Status!.Keys;
        var req = PageRequest.From(keysPage, settings.AdminListPageSize).ClampTo(all.Count);
        var keyPage = Paged<ApiKeyHealth>.Of(all.Skip(req.Offset).Take(req.Size).ToList(), all.Count, req);
        return View("Status", model with { KeyPage = keyPage });
    }

    [HttpGet("password")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    public async Task<IActionResult> Password(string? done, CancellationToken ct)
    {
        var settings = await settingsService.GetAsync(ct);
        return View(
            "Password",
            await PageAsync(AdminTab.Password, settings, SettingsForm.From(settings), [], Whitelist(done, DoneCodes), null, ct)
        );
    }

    // ------------------------------------------------------------ settings --
    [HttpPost("settings")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveSettings([FromForm] SettingsForm form, CancellationToken ct)
    {
        var current = await settingsService.GetAsync(ct);
        var errors = new List<string>();

        var siteName = form.SiteName?.Trim();
        if (string.IsNullOrEmpty(siteName) || siteName.Length > 60)
            errors.Add("SiteName");

        var banner = string.IsNullOrWhiteSpace(form.Banner) ? null : form.Banner.Trim();
        if (banner is { Length: > 280 })
            errors.Add("BannerTooLong");

        var tag = string.IsNullOrWhiteSpace(form.HomeAllianceTag) ? null : form.HomeAllianceTag.Trim();
        var kid = form.HomeKingdomId;
        if (kid is { } homeKid && !IdParsing.IsValidKingdomId(homeKid))
            errors.Add("HomeKingdomRange");
        else if (tag is { Length: > IdParsing.AllianceTagMaxLength })
            errors.Add("HomeTagTooLong");
        else if ((kid is null) != (tag is null))
            errors.Add("HomeAllianceIncomplete");

        if (form.InteractiveDailyReserve is not (>= 0 and <= 1_000_000))
            errors.Add("ReserveRange");
        if (form.PerIpPermitsPerMinute is not (>= SiteSettings.MinPerIpPermitsPerMinute and <= SiteSettings.MaxPerIpPermitsPerMinute))
            errors.Add("PermitsRange");
        if (form.AutoRefreshAgeHours is not (>= 0 and <= 720))
            errors.Add("AutoRefreshRange");
        if (form.HomeScoresRefreshMinutes is not (>= 1 and <= 1440))
            errors.Add("ScoresRefreshRange");
        if (form.HomeDataRefreshMinutes is not (>= 5 and <= 1440))
            errors.Add("DataRefreshRange");
        if (form.RefreshLogRetentionDays is not (>= 0 and <= 3650))
            errors.Add("RetentionRange");
        if (form.OverviewWindowHours is not (>= SiteSettings.MinOverviewWindowHours and <= SiteSettings.MaxOverviewWindowHours))
            errors.Add("OverviewWindowRange");
        if (form.JobStallMinutes is { } stallMinutes && !InRange(stallMinutes, SiteSettings.MinJobStallMinutes, SiteSettings.MaxJobStallMinutes))
            errors.Add("JobStallRange");

        // A field that was not posted keeps its stored value; a posted value must be inside its range.
        if (form.ListPageSize is { } listPageSize && !InRange(listPageSize, SiteSettings.MinListPageSize, SiteSettings.MaxListPageSize))
            errors.Add("ListPageSizeRange");
        if (
            form.AdminListPageSize is { } adminListPageSize
            && !InRange(adminListPageSize, SiteSettings.MinListPageSize, SiteSettings.MaxListPageSize)
        )
            errors.Add("AdminListPageSizeRange");
        if (
            form.RosterShowAllMax is { } rosterShowAll
            && !InRange(rosterShowAll, SiteSettings.MinRosterShowAllMax, SiteSettings.MaxRosterShowAllMax)
        )
            errors.Add("RosterShowAllMaxRange");
        if (
            form.SummaryCacheSeconds is { } cacheSeconds
            && !InRange(cacheSeconds, SiteSettings.MinSummaryCacheSeconds, SiteSettings.MaxSummaryCacheSeconds)
        )
            errors.Add("SummaryCacheRange");
        if (
            form.SummaryTimeoutSeconds is { } timeoutSeconds
            && !InRange(timeoutSeconds, SiteSettings.MinSummaryTimeoutSeconds, SiteSettings.MaxSummaryTimeoutSeconds)
        )
            errors.Add("SummaryTimeoutRange");
        if (
            form.UsageCheckSeconds is { } usageCheckSeconds
            && !InRange(usageCheckSeconds, SiteSettings.MinUsageCheckSeconds, SiteSettings.MaxUsageCheckSeconds)
        )
            errors.Add("UsageCheckSecondsRange");
        if (
            form.VisitorFetchSeconds is { } visitorFetchSeconds
            && !InRange(visitorFetchSeconds, SiteSettings.MinVisitorFetchSeconds, SiteSettings.MaxVisitorFetchSeconds)
        )
            errors.Add("VisitorFetchSecondsRange");
        if (
            form.LiveWaitSeconds is { } liveWaitSeconds
            && !InRange(liveWaitSeconds, SiteSettings.MinLiveWaitSeconds, SiteSettings.MaxLiveWaitSeconds)
        )
            errors.Add("LiveWaitSecondsRange");
        if (
            form.VisitorLaneWorkers is { } visitorLaneWorkers
            && !InRange(visitorLaneWorkers, SiteSettings.MinVisitorLaneWorkers, SiteSettings.MaxVisitorLaneWorkers)
        )
            errors.Add("VisitorLaneWorkersRange");
        if (
            form.VisitorLaneCapacity is { } visitorLaneCapacity
            && !InRange(visitorLaneCapacity, SiteSettings.MinVisitorLaneCapacity, SiteSettings.MaxVisitorLaneCapacity)
        )
            errors.Add("VisitorLaneCapacityRange");
        if (
            form.LivePollSeconds is { } livePollSeconds
            && !InRange(livePollSeconds, SiteSettings.MinLivePollSeconds, SiteSettings.MaxLivePollSeconds)
        )
            errors.Add("LivePollSecondsRange");
        if (
            form.LivePollMaxTries is { } livePollMaxTries
            && !InRange(livePollMaxTries, SiteSettings.MinLivePollMaxTries, SiteSettings.MaxLivePollMaxTries)
        )
            errors.Add("LivePollMaxTriesRange");
        if (
            form.StatusPollPermitsPerMinute is { } statusPollPermitsPerMinute
            && !InRange(statusPollPermitsPerMinute, SiteSettings.MinStatusPollPermitsPerMinute, SiteSettings.MaxStatusPollPermitsPerMinute)
        )
            errors.Add("StatusPollPermitsPerMinuteRange");
        if (
            form.SuggestionPermitsPerMinute is { } suggestionPermitsPerMinute
            && !InRange(suggestionPermitsPerMinute, SiteSettings.MinSuggestionPermitsPerMinute, SiteSettings.MaxSuggestionPermitsPerMinute)
        )
            errors.Add("SuggestionPermitsPerMinuteRange");
        if (form.PwaNetworkTimeoutMs is { } pwaTimeout && !InRange(pwaTimeout, SiteSettings.MinPwaNetworkTimeoutMs, SiteSettings.MaxPwaNetworkTimeoutMs))
            errors.Add("PwaNetworkTimeoutMsRange");
        if (form.PwaMaxStaticEntries is { } pwaEntries && !InRange(pwaEntries, SiteSettings.MinPwaMaxStaticEntries, SiteSettings.MaxPwaMaxStaticEntries))
            errors.Add("PwaMaxStaticEntriesRange");
        if (
            form.VisitorLanePerVisitor is { } visitorLanePerVisitor
            && !InRange(visitorLanePerVisitor, SiteSettings.MinVisitorLanePerVisitor, SiteSettings.MaxVisitorLanePerVisitor)
        )
            errors.Add("VisitorLanePerVisitorRange");
        if (
            form.TrafficMaxWindowDays is { } windowDays
            && !InRange(windowDays, SiteSettings.MinTrafficMaxWindowDays, SiteSettings.MaxTrafficMaxWindowDays)
        )
            errors.Add("TrafficWindowRange");
        if (
            form.RequestDeadlinePublicSeconds is { } publicDeadline
            && !InRange(publicDeadline, SiteSettings.MinRequestDeadlinePublicSeconds, SiteSettings.MaxRequestDeadlinePublicSeconds)
        )
            errors.Add("RequestDeadlinePublicSecondsRange");
        // A page waiting for game data as long as its own deadline would turn every slow page into an error instead of "fetching":
        // the wait must end at least two seconds before the public page deadline (checked on the values that would be saved).
        var effectiveWait = form.LiveWaitSeconds ?? current.LiveWaitSeconds;
        var effectiveDeadline = form.RequestDeadlinePublicSeconds ?? current.RequestDeadlinePublicSeconds;
        // Only when this save touches one of the two: a stored pair that already breaks the rule must not block saving anything else.
        if (
            (form.LiveWaitSeconds is { } newWait && newWait != current.LiveWaitSeconds
                || form.RequestDeadlinePublicSeconds is { } newDeadline && newDeadline != current.RequestDeadlinePublicSeconds)
            && !errors.Contains("LiveWaitSecondsRange")
            && !errors.Contains("RequestDeadlinePublicSecondsRange")
            && effectiveWait > effectiveDeadline - 2
        )
            errors.Add("LiveWaitBelowDeadline");
        if (
            form.RequestDeadlineAdminSeconds is { } adminDeadline
            && !InRange(adminDeadline, SiteSettings.MinRequestDeadlineAdminSeconds, SiteSettings.MaxRequestDeadlineAdminSeconds)
        )
            errors.Add("RequestDeadlineAdminSecondsRange");
        if (
            form.RequestDeadlineLongSeconds is { } longDeadline
            && !InRange(longDeadline, SiteSettings.MinRequestDeadlineLongSeconds, SiteSettings.MaxRequestDeadlineLongSeconds)
        )
            errors.Add("RequestDeadlineLongSecondsRange");
        if (
            form.GlobalPerIpPermitsPerMinute is { } globalPermits
            && !InRange(globalPermits, SiteSettings.MinGlobalPerIpPermitsPerMinute, SiteSettings.MaxGlobalPerIpPermitsPerMinute)
        )
            errors.Add("GlobalPerIpPermitsPerMinuteRange");
        if (
            form.ImagePerIpPermitsPerMinute is { } imagePermits
            && !InRange(imagePermits, SiteSettings.MinImagePerIpPermitsPerMinute, SiteSettings.MaxImagePerIpPermitsPerMinute)
        )
            errors.Add("ImagePerIpPermitsPerMinuteRange");
        if (form.ImageQueueLimit is { } imageQueue && !InRange(imageQueue, SiteSettings.MinImageQueueLimit, SiteSettings.MaxImageQueueLimit))
            errors.Add("ImageQueueLimitRange");
        if (form.ClaimRunWorkers is { } claimWorkers && !InRange(claimWorkers, SiteSettings.MinClaimRunWorkers, SiteSettings.MaxClaimRunWorkers))
            errors.Add("ClaimRunWorkersRange");
        if (form.ClaimRunKeepDays is { } claimKeep && !InRange(claimKeep, SiteSettings.MinClaimRunKeepDays, SiteSettings.MaxClaimRunKeepDays))
            errors.Add("ClaimRunKeepDaysRange");
        if (form.ClaimPollSeconds is { } claimPoll && !InRange(claimPoll, SiteSettings.MinClaimPollSeconds, SiteSettings.MaxClaimPollSeconds))
            errors.Add("ClaimPollSecondsRange");
        if (form.ClaimResultShownMinutes is { } claimShown && !InRange(claimShown, SiteSettings.MinClaimResultShownMinutes, SiteSettings.MaxClaimResultShownMinutes))
            errors.Add("ClaimResultShownMinutesRange");
        if (
            form.HistoryCountsCacheSeconds is { } historyCounts
            && !InRange(historyCounts, SiteSettings.MinHistoryCountsCacheSeconds, SiteSettings.MaxHistoryCountsCacheSeconds)
        )
            errors.Add("HistoryCountsCacheSecondsRange");
        if (form.ListFoldRows is { } foldRows && !InRange(foldRows, SiteSettings.MinListFoldRows, SiteSettings.MaxListFoldRows))
            errors.Add("ListFoldRowsRange");
        if (form.RecallDays is { } recallDays && !InRange(recallDays, SiteSettings.MinRecallDays, SiteSettings.MaxRecallDays))
            errors.Add("RecallDaysRange");
        if (
            form.KvkEntryLiveRows is { } liveRows
            && !InRange(liveRows, SiteSettings.MinKvkEntryLiveRows, SiteSettings.MaxKvkEntryLiveRows)
        )
            errors.Add("KvkEntryLiveRowsRange");
        if (
            form.WelcomeCodesShown is { } welcomeCodes
            && !InRange(welcomeCodes, SiteSettings.MinWelcomeCodesShown, SiteSettings.MaxWelcomeCodesShown)
        )
            errors.Add("WelcomeCodesShownRange");
        if (
            form.CodesBadgeFreshHours is { } badgeHours
            && !InRange(badgeHours, SiteSettings.MinCodesBadgeFreshHours, SiteSettings.MaxCodesBadgeFreshHours)
        )
            errors.Add("CodesBadgeFreshHoursRange");
        if (form.GiftMoodHours is { } giftMoodHours && !InRange(giftMoodHours, SiteSettings.MinGiftMoodHours, SiteSettings.MaxGiftMoodHours))
            errors.Add("GiftMoodHoursRange");
        if (form.MoodCacheSeconds is { } moodCacheSeconds && !InRange(moodCacheSeconds, SiteSettings.MinMoodCacheSeconds, SiteSettings.MaxMoodCacheSeconds))
            errors.Add("MoodCacheSecondsRange");
        if (form.ShareCardCacheMb is { } shareCardCacheMb && !InRange(shareCardCacheMb, SiteSettings.MinShareCardCacheMb, SiteSettings.MaxShareCardCacheMb))
            errors.Add("ShareCardCacheMbRange");
        if (form.ShareCardMaxAgeHours is { } shareCardMaxAgeHours && !InRange(shareCardMaxAgeHours, SiteSettings.MinShareCardMaxAgeHours, SiteSettings.MaxShareCardMaxAgeHours))
            errors.Add("ShareCardMaxAgeHoursRange");
        if (form.ShareCardRenderSlots is { } shareCardRenderSlots && !InRange(shareCardRenderSlots, SiteSettings.MinShareCardRenderSlots, SiteSettings.MaxShareCardRenderSlots))
            errors.Add("ShareCardRenderSlotsRange");

        // The theme boxes are only judged when the page posted them; unknown names are dropped, a form with none ticked is refused.
        var enabledThemes = form.EnabledThemesPosted
            ? SiteSettings.AllThemes.Where(t => form.EnabledThemes.Contains(t, StringComparer.Ordinal)).ToList()
            : current.EnabledThemes.ToList();
        if (enabledThemes.Count == 0)
            errors.Add("EnabledThemesNone");
        // Stage names: trimmed, lower-case, no repeats; a form without the field keeps the stored list, an empty field clears it.
        var battleStages = form.KvkBattleStages is null
            ? current.KvkBattleStages.ToList()
            : form.KvkBattleStages.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.ToLowerInvariant())
                .Distinct(StringComparer.Ordinal)
                .ToList();
        if (battleStages.Count > SiteSettings.MaxKvkBattleStages || battleStages.Any(x => x.Length > SiteSettings.MaxKvkBattleStageLength))
            errors.Add("KvkBattleStagesInvalid");
        var defaultTheme = string.IsNullOrWhiteSpace(form.DefaultTheme) ? current.DefaultTheme : form.DefaultTheme.Trim();
        if (defaultTheme != "auto" && !enabledThemes.Contains(defaultTheme, StringComparer.Ordinal))
            errors.Add("DefaultThemeNotEnabled");

        var cultures = (form.EnabledCultures ?? "")
            .Split(CultureSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(SiteCultures.TryParse)
            .ToList();
        var defaultCulture = SiteCultures.TryParse(form.DefaultCulture);
        var enabledNames = new List<string>();
        if (cultures.Count == 0 || cultures.Any(c => c is null) || defaultCulture is null)
        {
            errors.Add("InvalidCulture");
        }
        else
        {
            enabledNames = cultures.Select(c => c!.Name).Distinct(StringComparer.Ordinal).ToList();
            if (!enabledNames.Contains(defaultCulture.Name, StringComparer.Ordinal))
                errors.Add("DefaultCultureNotEnabled");
        }

        // Start from the stored names: a language that is not submitted (disabled, or the default) keeps its entry.
        // A submitted field replaces its language's entry; a blank one removes it.
        var localizedNames = current.LocalizedSiteNames is { } stored
            ? new Dictionary<string, string>(stored, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var culture in cultures.Where(c => c is not null).DistinctBy(c => c!.TwoLetterISOLanguageName))
        {
            var language = culture!.TwoLetterISOLanguageName;
            if (language == defaultCulture?.TwoLetterISOLanguageName || !form.LocalizedSiteNames.TryGetValue(language, out var posted))
                continue;

            var localizedName = posted?.Trim();
            if (string.IsNullOrEmpty(localizedName))
                localizedNames.Remove(language);
            else if (localizedName.Length > 60)
            {
                if (!errors.Contains("LocalizedSiteName"))
                    errors.Add("LocalizedSiteName");
            }
            else
                localizedNames[language] = localizedName;
        }

        // The default language's name is SiteName, which has its own field; a stored entry for it would shadow that field.
        if (defaultCulture is not null)
            localizedNames.Remove(defaultCulture.TwoLetterISOLanguageName);

        // Only spend an API call when everything else is valid and the alliance actually changed.
        if (
            errors.Count == 0
            && kid is { } k
            && tag is not null
            && (k != current.HomeKingdomId || !string.Equals(tag, current.HomeAllianceTag, StringComparison.Ordinal))
        )
        {
            using var source = ApiCallSource.Use(ApiCallSource.Admin);
            var lookup = await mightPulse.GetAllianceAsync(k, tag, AllianceIncludes.Info, ct: ct);
            if (lookup.Status != MightPulseStatus.Ok)
                errors.Add("HomeAllianceNotFound");
        }

        if (errors.Count > 0)
        {
            return View("Settings", await PageAsync(AdminTab.Settings, current, form, errors, null, null, ct));
        }

        await settingsService.SaveAsync(
            current with
            {
                HomeKingdomId = kid,
                HomeAllianceTag = tag,
                SiteName = siteName!,
                LocalizedSiteNames = localizedNames,
                Banner = banner,
                EnabledCultures = enabledNames,
                DefaultCulture = defaultCulture!.Name,
                InteractiveDailyReserve = form.InteractiveDailyReserve!.Value,
                PerIpPermitsPerMinute = form.PerIpPermitsPerMinute!.Value,
                AutoRefreshAgeHours = form.AutoRefreshAgeHours!.Value,
                HomeScoresRefreshMinutes = form.HomeScoresRefreshMinutes!.Value,
                HomeDataRefreshMinutes = form.HomeDataRefreshMinutes!.Value,
                RefreshLogRetentionDays = form.RefreshLogRetentionDays!.Value,
                OverviewWindowHours = form.OverviewWindowHours!.Value,
                JobStallMinutes = form.JobStallMinutes ?? current.JobStallMinutes,
                ListPageSize = form.ListPageSize ?? current.ListPageSize,
                DefaultTheme = defaultTheme,
                EnabledThemes = enabledThemes,
                KvkBattleStages = battleStages,
                GiftMoodHours = form.GiftMoodHours ?? current.GiftMoodHours,
                MoodCacheSeconds = form.MoodCacheSeconds ?? current.MoodCacheSeconds,
                ShareCardCacheMb = form.ShareCardCacheMb ?? current.ShareCardCacheMb,
                ShareCardMaxAgeHours = form.ShareCardMaxAgeHours ?? current.ShareCardMaxAgeHours,
                ShareCardRenderSlots = form.ShareCardRenderSlots ?? current.ShareCardRenderSlots,
                AdminListPageSize = form.AdminListPageSize ?? current.AdminListPageSize,
                RosterShowAllMax = form.RosterShowAllMax ?? current.RosterShowAllMax,
                AdminMenuFind = form.AdminMenuFind ?? current.AdminMenuFind,
                SummaryCacheSeconds = form.SummaryCacheSeconds ?? current.SummaryCacheSeconds,
                SummaryTimeoutSeconds = form.SummaryTimeoutSeconds ?? current.SummaryTimeoutSeconds,
                UsageCheckSeconds = form.UsageCheckSeconds ?? current.UsageCheckSeconds,
                VisitorFetchSeconds = form.VisitorFetchSeconds ?? current.VisitorFetchSeconds,
                LiveWaitSeconds = form.LiveWaitSeconds ?? current.LiveWaitSeconds,
                VisitorLaneWorkers = form.VisitorLaneWorkers ?? current.VisitorLaneWorkers,
                VisitorLaneCapacity = form.VisitorLaneCapacity ?? current.VisitorLaneCapacity,
                LivePollSeconds = form.LivePollSeconds ?? current.LivePollSeconds,
                LivePollMaxTries = form.LivePollMaxTries ?? current.LivePollMaxTries,
                StatusPollPermitsPerMinute = form.StatusPollPermitsPerMinute ?? current.StatusPollPermitsPerMinute,
                SuggestionPermitsPerMinute = form.SuggestionPermitsPerMinute ?? current.SuggestionPermitsPerMinute,
                PwaEnabled = form.PwaPosted ? form.PwaEnabled : current.PwaEnabled,
                PwaNetworkTimeoutMs = form.PwaNetworkTimeoutMs ?? current.PwaNetworkTimeoutMs,
                PwaMaxStaticEntries = form.PwaMaxStaticEntries ?? current.PwaMaxStaticEntries,
                VisitorLanePerVisitor = form.VisitorLanePerVisitor ?? current.VisitorLanePerVisitor,
                TrafficMaxWindowDays = form.TrafficMaxWindowDays ?? current.TrafficMaxWindowDays,
                RequestDeadlinePublicSeconds = form.RequestDeadlinePublicSeconds ?? current.RequestDeadlinePublicSeconds,
                RequestDeadlineAdminSeconds = form.RequestDeadlineAdminSeconds ?? current.RequestDeadlineAdminSeconds,
                RequestDeadlineLongSeconds = form.RequestDeadlineLongSeconds ?? current.RequestDeadlineLongSeconds,
                GlobalPerIpPermitsPerMinute = form.GlobalPerIpPermitsPerMinute ?? current.GlobalPerIpPermitsPerMinute,
                ImagePerIpPermitsPerMinute = form.ImagePerIpPermitsPerMinute ?? current.ImagePerIpPermitsPerMinute,
                ImageQueueLimit = form.ImageQueueLimit ?? current.ImageQueueLimit,
                ClaimRunWorkers = form.ClaimRunWorkers ?? current.ClaimRunWorkers,
                ClaimRunKeepDays = form.ClaimRunKeepDays ?? current.ClaimRunKeepDays,
                ClaimPollSeconds = form.ClaimPollSeconds ?? current.ClaimPollSeconds,
                ClaimResultShownMinutes = form.ClaimResultShownMinutes ?? current.ClaimResultShownMinutes,
                HistoryCountsCacheSeconds = form.HistoryCountsCacheSeconds ?? current.HistoryCountsCacheSeconds,
                ListFoldRows = form.ListFoldRows ?? current.ListFoldRows,
                RecallEnabled = form.RecallEnabled ?? current.RecallEnabled,
                RecallDays = form.RecallDays ?? current.RecallDays,
                KvkEntryLiveRows = form.KvkEntryLiveRows ?? current.KvkEntryLiveRows,
                WelcomeCodesShown = form.WelcomeCodesShown ?? current.WelcomeCodesShown,
                CodesTabBadge = form.CodesTabBadge ?? current.CodesTabBadge,
                CodesBadgeFreshHours = form.CodesBadgeFreshHours ?? current.CodesBadgeFreshHours,
                LanguageButton = form.LanguageButton ?? current.LanguageButton,
                SubnavStrip = form.SubnavStrip ?? current.SubnavStrip,
                TabbarSearchButton = form.TabbarSearchButton ?? current.TabbarSearchButton,
            },
            ct
        );
        return RedirectToTab(AdminTab.Settings, "saved");
    }

    // ------------------------------------------------------ home feed and claim --
    [HttpPost("home-feed")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SaveHomeFeed([FromForm] HomeFeedForm form, CancellationToken ct)
    {
        var current = await settingsService.GetAsync(ct);

        // Every field is required and must be inside its range; nothing is saved unless all five pass.
        if (
            form.Items is not (>= 3 and <= 15)
            || form.WatchScan is not (>= 1 and <= 30)
            || form.MinChangePercent is not (>= 0.5 and <= 50)
            || form.CacheMinutes is not (>= 0 and <= 120)
            || form.ClaimMaxCodes is not (>= 1 and <= 30)
        )
        {
            return View(
                "Settings",
                await PageAsync(AdminTab.Settings, current, SettingsForm.From(current), ["HomeFeedRange"], null, null, ct, form)
            );
        }

        await settingsService.SaveAsync(
            current with
            {
                HomeFeedItems = form.Items!.Value,
                HomeFeedWatchScan = form.WatchScan!.Value,
                HomeFeedMinChangePercent = form.MinChangePercent!.Value,
                HomeFeedCacheMinutes = form.CacheMinutes!.Value,
                HomeClaimMaxCodes = form.ClaimMaxCodes!.Value,
            },
            ct
        );
        return RedirectToTab(AdminTab.Settings, "saved");
    }

    // ------------------------------------------------------------ controls --
    [HttpPost("cache/clear")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public IActionResult ClearCache()
    {
        cache.Clear();
        return RedirectToTab(AdminTab.Controls, "cache");
    }

    [HttpPost("cached-only")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> CachedOnly([FromForm] bool enabled, CancellationToken ct)
    {
        var current = await settingsService.GetAsync(ct);
        await settingsService.SaveAsync(current with { CachedOnlyMode = enabled }, ct);
        return RedirectToTab(AdminTab.Controls, enabled ? "cached-on" : "cached-off");
    }

    [HttpPost("test-connection")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    [RequestDeadline(DeadlineKind.Long)]
    public async Task<IActionResult> TestConnection(CancellationToken ct)
    {
        var result = await mightPulse.GetUsageAsync(ct);
        return RedirectToTab(AdminTab.Controls, conn: result.Status);
    }

    [HttpGet("backup")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [RequestDeadline(DeadlineKind.Long)]
    public async Task<IActionResult> Backup(CancellationToken ct)
    {
        if (!backupGate.TryEnter())
            return RedirectToTab(AdminTab.Controls, "backup-busy");

        // The dump goes to a temp file, not memory. The gate covers the whole backup, the download included: on success it is
        // released by a BackupLease that the response disposes when the request has finished. Every other path releases it
        // here, after the file is closed.
        FileStream? file = null;
        var handedOff = false;
        try
        {
            var path = Path.Combine(backupGate.TempDirectory, "kingshot-backup-" + Guid.NewGuid().ToString("N") + ".sql");
            file = BackupGate.CreateDumpFile(path);

            // The dump is long database work: background pool and its 120 s command timeout, not a page's 30 s. The scope
            // opens before the connection and closes right after the export, so it covers the pool the connection is taken
            // from and does not outlive the database work (the file download below is not database work).
            using (DbLane.UseBackground())
            await using (var conn = await db.OpenAsync(readOnly: false, ct))
            {
                // Awaited to its end, whatever it did, before this method can delete the file. A cancelled request stops the
                // export at its next write, and the cancellation then reaches the deadline middleware.
                await backupExport.RunAsync(conn, file, ct);
            }

            ct.ThrowIfCancellationRequested();
            file.Position = 0;
            Response.Headers.CacheControl = "no-store";
            Response.RegisterForDispose(new BackupLease(file, backupGate));
            handedOff = true;
            return File(file, "application/sql", $"kingshot-{DateTime.UtcNow:yyyyMMdd}.sql");
        }
        finally
        {
            if (!handedOff)
            {
                file?.Dispose();
                backupGate.Exit();
            }
        }
    }

    // ------------------------------------------------------------ password --
    [HttpPost("password")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ChangePassword([FromForm] string? current, [FromForm] string? next, CancellationToken ct)
    {
        string? error = null;
        if (string.IsNullOrEmpty(next) || next.Length < AdminCredentialService.MinPasswordLength)
            error = "PasswordTooShort";
        else if (!await credentials.ChangePasswordAsync(current ?? "", next, ct))
            error = "PasswordChangeFailed";

        if (error is not null)
        {
            var settings = await settingsService.GetAsync(ct);
            return View("Password", await PageAsync(AdminTab.Password, settings, SettingsForm.From(settings), [error], null, null, ct));
        }

        return RedirectToTab(AdminTab.Password, "password");
    }

    // ---------------------------------------------------------- sign-in/out --
    [HttpGet("login")]
    [AllowAnonymous]
    public async Task<IActionResult> Login(string? returnUrl, CancellationToken ct) =>
        View(await BuildAsync(returnUrl, LoginOutcome.None, ct));

    [HttpPost("login")]
    [AllowAnonymous]
    [Audit("auth.admin.login")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Login([FromForm] string? password, [FromForm] string? returnUrl, CancellationToken ct)
    {
        if (!await credentials.IsConfiguredAsync(ct))
        {
            return View(await BuildAsync(returnUrl, LoginOutcome.None, ct));
        }

        var key = ClientKey;
        if (await throttle.IsLockedOutAsync(key, ct))
        {
            AuditLog.Annotate(HttpContext, outcome: "locked-out");
            return View(await BuildAsync(returnUrl, LoginOutcome.LockedOut, ct));
        }

        if (!await credentials.VerifyAsync(password ?? "", ct))
        {
            await throttle.RecordFailureAsync(key, ct);
            var outcome = await throttle.IsLockedOutAsync(key, ct) ? LoginOutcome.LockedOut : LoginOutcome.WrongPassword;
            AuditLog.Annotate(HttpContext, outcome: outcome == LoginOutcome.LockedOut ? "locked-out" : "wrong-password");
            return View(await BuildAsync(returnUrl, outcome, ct));
        }

        await throttle.ResetAsync(key, ct);
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, "owner"), new Claim(ClaimTypes.Role, Kingshot_Utils.Features.Accounts.Roles.Owner)],
            AdminAuth.Scheme
        );
        await HttpContext.SignInAsync(AdminAuth.Scheme, new ClaimsPrincipal(identity));

        return Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl!) : Redirect("/admin");
    }

    // ---------------------------------------------------------------- claim --
    // The owner role is claimed by a signed-in account that knows the owner password, only while there is no owner. These
    // actions authorize themselves (a signed-in account who is not yet an owner cannot satisfy the Owner policy).
    [HttpGet("claim")]
    [AllowAnonymous]
    public async Task<IActionResult> Claim(CancellationToken ct)
    {
        if (await ClaimGateAsync(ct) is { } blocked)
            return blocked;
        return View(await BuildAsync(null, LoginOutcome.None, ct));
    }

    [HttpPost("claim")]
    [AllowAnonymous]
    [Audit("auth.owner.claim")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Claim([FromForm] string? password, CancellationToken ct)
    {
        if (await ClaimGateAsync(ct) is { } blocked)
            return blocked;
        if (!await credentials.IsConfiguredAsync(ct))
        {
            return View(await BuildAsync(null, LoginOutcome.None, ct));
        }

        var key = ClientKey;
        if (await throttle.IsLockedOutAsync(key, ct))
        {
            AuditLog.Annotate(HttpContext, outcome: "locked-out");
            return View(await BuildAsync(null, LoginOutcome.LockedOut, ct));
        }

        if (!await credentials.VerifyAsync(password ?? "", ct))
        {
            await throttle.RecordFailureAsync(key, ct);
            var outcome = await throttle.IsLockedOutAsync(key, ct) ? LoginOutcome.LockedOut : LoginOutcome.WrongPassword;
            AuditLog.Annotate(HttpContext, outcome: outcome == LoginOutcome.LockedOut ? "locked-out" : "wrong-password");
            return View(await BuildAsync(null, outcome, ct));
        }

        await throttle.ResetAsync(key, ct);
        var userId = visitor.UserId!.Value;
        if (await accounts.ClaimOwnerAsync(userId, ct) != ClaimOwnerResult.Claimed)
        {
            return StatusCode(StatusCodes.Status403Forbidden);
        }

        // Re-issue the site cookie so the owner role is on it straight away.
        if (await accounts.GetAsync(userId, ct) is { } user)
        {
            await UserSignIn.SignInAsync(HttpContext, user, time);
        }

        return Redirect("/admin");
    }

    /// <summary>Null when the claim form may be used; otherwise the response that stops the request.</summary>
    private async Task<IActionResult?> ClaimGateAsync(CancellationToken ct)
    {
        if (visitor.UserId is not { } uid)
            return Challenge(AuthSchemes.User);

        // The account's own ownership decides, not the merged IsOwner (which a break-glass cookie also sets).
        if (await accounts.IsOwnerAsync(uid, ct))
            return Redirect("/admin");
        if (await accounts.OwnerExistsAsync(ct))
            return StatusCode(StatusCodes.Status403Forbidden);
        return null;
    }

    [HttpPost("logout")]
    [Authorize(Policy = AdminAuth.OwnerPolicy)]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Logout(CancellationToken ct)
    {
        await HttpContext.RequestServices.GetRequiredService<Kingshot_Utils.Features.ViewAs.ViewAsService>().EndAllForSignOutAsync(HttpContext, ct);
        await HttpContext.SignOutAsync(AdminAuth.Scheme);
        return Redirect("/");
    }

    private async Task<LoginViewModel> BuildAsync(string? returnUrl, LoginOutcome outcome, CancellationToken ct) =>
        new(await credentials.IsConfiguredAsync(ct), outcome, Url.IsLocalUrl(returnUrl) ? returnUrl : null);
}
