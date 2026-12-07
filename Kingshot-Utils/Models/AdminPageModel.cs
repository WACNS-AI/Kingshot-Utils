using Kingshot_Utils.Features.AdminSite;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Models;

/// <summary>Settings form fields as the owner types them; <c>EnabledCultures</c> is a comma-separated list.</summary>
public sealed class SettingsForm
{
    public int? HomeKingdomId { get; set; }
    public string? HomeAllianceTag { get; set; }
    public string? SiteName { get; set; }

    /// <summary>Site names for the enabled languages other than the default, keyed by two-letter code (blank = use the site name).</summary>
    public Dictionary<string, string> LocalizedSiteNames { get; set; } = new();
    public string? Banner { get; set; }
    public string? EnabledCultures { get; set; }
    public string? DefaultCulture { get; set; }
    public int? InteractiveDailyReserve { get; set; }
    public int? PerIpPermitsPerMinute { get; set; }
    public int? AutoRefreshAgeHours { get; set; }
    public int? HomeScoresRefreshMinutes { get; set; }
    public int? HomeDataRefreshMinutes { get; set; }
    public int? RefreshLogRetentionDays { get; set; }
    public int? OverviewWindowHours { get; set; }
    public int? JobStallMinutes { get; set; }
    public int? ListPageSize { get; set; }
    public int? AdminListPageSize { get; set; }
    public int? RosterShowAllMax { get; set; }
    public bool? AdminMenuFind { get; set; }
    public int? SummaryCacheSeconds { get; set; }
    public int? SummaryTimeoutSeconds { get; set; }
    public int? TrafficMaxWindowDays { get; set; }
    public int? UsageCheckSeconds { get; set; }
    public int? VisitorFetchSeconds { get; set; }
    public int? LiveWaitSeconds { get; set; }
    public int? VisitorLaneWorkers { get; set; }
    public int? VisitorLaneCapacity { get; set; }
    public int? LivePollSeconds { get; set; }
    public int? LivePollMaxTries { get; set; }
    public int? StatusPollPermitsPerMinute { get; set; }
    public int? SuggestionPermitsPerMinute { get; set; }

    /// <summary>The "install the site" switch. Only meaningful when <see cref="PwaPosted"/> is set (a form without the box keeps the stored value).</summary>
    public bool PwaEnabled { get; set; }
    public bool PwaPosted { get; set; }
    public int? PwaNetworkTimeoutMs { get; set; }
    public int? PwaMaxStaticEntries { get; set; }
    public int? VisitorLanePerVisitor { get; set; }
    public int? RequestDeadlinePublicSeconds { get; set; }
    public int? RequestDeadlineAdminSeconds { get; set; }
    public int? RequestDeadlineLongSeconds { get; set; }
    public int? GlobalPerIpPermitsPerMinute { get; set; }
    public int? ImagePerIpPermitsPerMinute { get; set; }
    public int? ImageQueueLimit { get; set; }
    public int? ClaimRunWorkers { get; set; }
    public int? ClaimRunKeepDays { get; set; }
    public int? ClaimPollSeconds { get; set; }
    public int? ClaimResultShownMinutes { get; set; }
    public int? HistoryCountsCacheSeconds { get; set; }
    public int? ListFoldRows { get; set; }
    public bool? RecallEnabled { get; set; }
    public int? RecallDays { get; set; }
    public int? KvkEntryLiveRows { get; set; }
    public int? WelcomeCodesShown { get; set; }
    public bool? CodesTabBadge { get; set; }
    public int? CodesBadgeFreshHours { get; set; }
    public bool? LanguageButton { get; set; }
    public bool? SubnavStrip { get; set; }
    public bool? TabbarSearchButton { get; set; }
    public string? DefaultTheme { get; set; }

    /// <summary>The ticked theme boxes. Only meaningful when <see cref="EnabledThemesPosted"/> is set (a form that did not carry the boxes keeps the stored list).</summary>
    public List<string> EnabledThemes { get; set; } = [];

    /// <summary>Hidden marker the settings page posts beside the theme boxes, so "none ticked" differs from "boxes not on the form".</summary>
    public bool EnabledThemesPosted { get; set; }
    public int? GiftMoodHours { get; set; }

    /// <summary>Comma-separated stage names; null (a form without the field) keeps the stored list, an empty field clears it.</summary>
    [System.ComponentModel.DataAnnotations.DisplayFormat(ConvertEmptyStringToNull = false)]
    public string? KvkBattleStages { get; set; }
    public int? MoodCacheSeconds { get; set; }
    public int? ShareCardCacheMb { get; set; }
    public int? ShareCardMaxAgeHours { get; set; }
    public int? ShareCardRenderSlots { get; set; }

    public static SettingsForm From(SiteSettings s) =>
        new()
        {
            HomeKingdomId = s.HomeKingdomId,
            HomeAllianceTag = s.HomeAllianceTag,
            SiteName = s.SiteName,
            LocalizedSiteNames = new Dictionary<string, string>(s.LocalizedSiteNames),
            Banner = s.Banner,
            EnabledCultures = string.Join(", ", s.EnabledCultures),
            DefaultCulture = s.DefaultCulture,
            InteractiveDailyReserve = s.InteractiveDailyReserve,
            PerIpPermitsPerMinute = s.PerIpPermitsPerMinute,
            AutoRefreshAgeHours = s.AutoRefreshAgeHours,
            HomeScoresRefreshMinutes = s.HomeScoresRefreshMinutes,
            HomeDataRefreshMinutes = s.HomeDataRefreshMinutes,
            RefreshLogRetentionDays = s.RefreshLogRetentionDays,
            OverviewWindowHours = s.OverviewWindowHours,
            JobStallMinutes = s.JobStallMinutes,
            ListPageSize = s.ListPageSize,
            AdminListPageSize = s.AdminListPageSize,
            RosterShowAllMax = s.RosterShowAllMax,
            AdminMenuFind = s.AdminMenuFind,
            SummaryCacheSeconds = s.SummaryCacheSeconds,
            SummaryTimeoutSeconds = s.SummaryTimeoutSeconds,
            TrafficMaxWindowDays = s.TrafficMaxWindowDays,
            UsageCheckSeconds = s.UsageCheckSeconds,
            VisitorFetchSeconds = s.VisitorFetchSeconds,
            LiveWaitSeconds = s.LiveWaitSeconds,
            VisitorLaneWorkers = s.VisitorLaneWorkers,
            VisitorLaneCapacity = s.VisitorLaneCapacity,
            LivePollSeconds = s.LivePollSeconds,
            LivePollMaxTries = s.LivePollMaxTries,
            StatusPollPermitsPerMinute = s.StatusPollPermitsPerMinute,
            SuggestionPermitsPerMinute = s.SuggestionPermitsPerMinute,
            PwaEnabled = s.PwaEnabled,
            PwaPosted = true,
            PwaNetworkTimeoutMs = s.PwaNetworkTimeoutMs,
            PwaMaxStaticEntries = s.PwaMaxStaticEntries,
            VisitorLanePerVisitor = s.VisitorLanePerVisitor,
            RequestDeadlinePublicSeconds = s.RequestDeadlinePublicSeconds,
            RequestDeadlineAdminSeconds = s.RequestDeadlineAdminSeconds,
            RequestDeadlineLongSeconds = s.RequestDeadlineLongSeconds,
            GlobalPerIpPermitsPerMinute = s.GlobalPerIpPermitsPerMinute,
            ImagePerIpPermitsPerMinute = s.ImagePerIpPermitsPerMinute,
            ImageQueueLimit = s.ImageQueueLimit,
            ClaimRunWorkers = s.ClaimRunWorkers,
            ClaimRunKeepDays = s.ClaimRunKeepDays,
            ClaimPollSeconds = s.ClaimPollSeconds,
            ClaimResultShownMinutes = s.ClaimResultShownMinutes,
            HistoryCountsCacheSeconds = s.HistoryCountsCacheSeconds,
            ListFoldRows = s.ListFoldRows,
            RecallEnabled = s.RecallEnabled,
            RecallDays = s.RecallDays,
            KvkEntryLiveRows = s.KvkEntryLiveRows,
            WelcomeCodesShown = s.WelcomeCodesShown,
            CodesTabBadge = s.CodesTabBadge,
            CodesBadgeFreshHours = s.CodesBadgeFreshHours,
            LanguageButton = s.LanguageButton,
            SubnavStrip = s.SubnavStrip,
            TabbarSearchButton = s.TabbarSearchButton,
            DefaultTheme = s.DefaultTheme,
            EnabledThemes = s.EnabledThemes.ToList(),
            EnabledThemesPosted = true,
            GiftMoodHours = s.GiftMoodHours,
            KvkBattleStages = string.Join(", ", s.KvkBattleStages),
            MoodCacheSeconds = s.MoodCacheSeconds,
            ShareCardCacheMb = s.ShareCardCacheMb,
            ShareCardMaxAgeHours = s.ShareCardMaxAgeHours,
            ShareCardRenderSlots = s.ShareCardRenderSlots,
        };
}

/// <summary>Home feed and claim limits as the owner types them (Admin → Settings → Home feed and claim). Every field is required.</summary>
public sealed class HomeFeedForm
{
    public int? Items { get; set; }
    public int? WatchScan { get; set; }
    public double? MinChangePercent { get; set; }
    public int? CacheMinutes { get; set; }
    public int? ClaimMaxCodes { get; set; }

    public static HomeFeedForm From(SiteSettings s) =>
        new()
        {
            Items = s.HomeFeedItems,
            WatchScan = s.HomeFeedWatchScan,
            MinChangePercent = s.HomeFeedMinChangePercent,
            CacheMinutes = s.HomeFeedCacheMinutes,
            ClaimMaxCodes = s.HomeClaimMaxCodes,
        };
}

public enum AdminTab
{
    Settings,
    Controls,
    Status,
    Password,
}

/// <param name="Errors">Codes that map to <c>Admin.Error.{code}</c> resources.</param>
/// <param name="Done">Whitelisted code of the action that just succeeded (<c>Admin.Done.{code}</c>).</param>
/// <param name="Connection">Result of the last connection test, shown on the Controls tab.</param>
/// <param name="KeyPage">One page of the Status tab's key list (null on every other tab).</param>
/// <param name="HomeFeed">The Home feed and claim fields: what the owner last sent, or the stored values.</param>
public sealed record AdminPageModel(
    AdminTab Tab,
    SiteSettings Settings,
    SettingsForm Form,
    AdminStatus? Status,
    IReadOnlyList<string> Errors,
    string? Done,
    MightPulseStatus? Connection,
    Paged<ApiKeyHealth>? KeyPage = null,
    HomeFeedForm? HomeFeed = null
);
