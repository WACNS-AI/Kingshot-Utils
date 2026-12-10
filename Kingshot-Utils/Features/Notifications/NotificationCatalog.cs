using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.Me;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>The notification type keys. A type's identity is fixed here; everything tunable about it is a setting (<see cref="NotifySettings"/>).</summary>
public static class NotifyTypes
{
    public const string GiftCodeNew = "gift.code.new";
    public const string GiftCodeExpiring = "gift.code.expiring";
    public const string GiftAutoClaimed = "gift.autoclaimed";
    public const string EventNew = "event.new";
    public const string ScheduleStarting = "schedule.starting";
    public const string ScheduleRescheduled = "schedule.rescheduled";
    public const string LineupPublished = "lineup.published";
    public const string SignupPromoted = "signup.promoted";
    public const string SignupWaitlisted = "signup.waitlisted";
    public const string KvkDayEnded = "kvk.day.ended";
    public const string KvkRanksFinal = "kvk.ranks.final";
    public const string BearResults = "bear.results";
    public const string TargetAlert = "target.alert";
    public const string ClaimDecided = "claim.decided";
    public const string AccountVerified = "account.verified";
    public const string AccountWelcome = "account.welcome";
    public const string SiteChangelog = "site.changelog";
    public const string AdminRemoval = "admin.removal";
}

/// <summary>
/// The seed values of a type's settings (the table in the spec, section 6.1). Nothing reads these at run time: they are the defaults of the
/// catalog settings <c>notify.type.&lt;key&gt;.*</c>, and the owner changes them in admin.
/// </summary>
public sealed record NotificationDefaults(
    bool Enabled,
    bool InApp,
    bool Push,
    bool Targets,
    int BatchSeconds,
    int DedupeMinutes,
    int TtlHours,
    bool IgnoresQuiet = false,
    int Priority = 5
);

/// <summary>Every notification type, and which domain events are handled here or deliberately ignored.</summary>
public sealed class NotificationCatalog : INotificationCatalog
{
    private static NotificationType T(string key, string group, string? feature, bool targets, bool many = false) =>
        new(key, group, feature, targets, true, $"Notify.Type.{key}.Title", $"Notify.Type.{key}.Body", many ? $"Notify.Type.{key}.Grouped" : null);

    /// <summary>The types, in the order the admin lists them (grouped as the user's settings page groups them).</summary>
    public static IReadOnlyList<NotificationType> All { get; } =
    [
        T(NotifyTypes.GiftCodeNew, "giftcodes", GiftCodeFeatures.List, true, many: true),
        T(NotifyTypes.GiftCodeExpiring, "giftcodes", GiftCodeFeatures.List, false),
        T(NotifyTypes.GiftAutoClaimed, "giftcodes", GiftCodeFeatures.Redeem, false, many: true),
        T(NotifyTypes.EventNew, "events", EventFeatures.Calendar, true),
        T(NotifyTypes.ScheduleStarting, "events", EventFeatures.Calendar, true),
        T(NotifyTypes.ScheduleRescheduled, "events", EventFeatures.Calendar, true),
        T(NotifyTypes.LineupPublished, "signups", EventFeatures.Signups, true),
        T(NotifyTypes.SignupPromoted, "signups", EventFeatures.Signups, false),
        T(NotifyTypes.SignupWaitlisted, "signups", EventFeatures.Signups, false),
        T(NotifyTypes.KvkDayEnded, "kvk", "kvk.matchups", true),
        T(NotifyTypes.KvkRanksFinal, "kvk", "kvk.matchups", true),
        T(NotifyTypes.BearResults, "bear", BearHuntFeatures.View, true),
        T(NotifyTypes.TargetAlert, "targets", null, false, many: true),
        T(NotifyTypes.ClaimDecided, "account", null, false),
        T(NotifyTypes.AccountVerified, "account", null, false),
        T(NotifyTypes.AccountWelcome, "account", null, false),
        T(NotifyTypes.SiteChangelog, "site", null, false),
        T(NotifyTypes.AdminRemoval, "site", null, false, many: true),
    ];

    /// <summary>The seed settings of each type (spec table 6.1; <c>signup.waitlisted</c> is off, section 4.1).</summary>
    public static IReadOnlyDictionary<string, NotificationDefaults> Defaults { get; } =
        new Dictionary<string, NotificationDefaults>(StringComparer.Ordinal)
        {
            [NotifyTypes.GiftCodeNew] = new(true, true, true, true, 120, 0, 24),
            [NotifyTypes.GiftCodeExpiring] = new(true, true, false, false, 0, 0, 24),
            [NotifyTypes.GiftAutoClaimed] = new(true, true, true, false, 300, 0, 48),
            [NotifyTypes.EventNew] = new(true, true, false, true, 600, 0, 72),
            [NotifyTypes.ScheduleStarting] = new(true, true, true, true, 0, 0, 24),
            [NotifyTypes.ScheduleRescheduled] = new(true, true, true, true, 0, 10, 24),
            [NotifyTypes.LineupPublished] = new(true, true, true, true, 0, 30, 24),
            [NotifyTypes.SignupPromoted] = new(true, true, true, false, 0, 0, 24),
            [NotifyTypes.SignupWaitlisted] = new(false, false, false, false, 0, 0, 24),
            [NotifyTypes.KvkDayEnded] = new(true, true, false, true, 0, 0, 24),
            [NotifyTypes.KvkRanksFinal] = new(true, true, false, true, 0, 0, 24),
            [NotifyTypes.BearResults] = new(true, true, true, true, 0, 120, 24),
            [NotifyTypes.TargetAlert] = new(true, true, false, false, 900, 360, 24),
            [NotifyTypes.ClaimDecided] = new(true, true, true, false, 0, 0, 168),
            [NotifyTypes.AccountVerified] = new(true, true, false, false, 0, 0, 168),
            [NotifyTypes.AccountWelcome] = new(true, true, false, false, 0, 0, 720),
            [NotifyTypes.SiteChangelog] = new(true, true, false, false, 0, 0, 168),
            [NotifyTypes.AdminRemoval] = new(true, true, true, false, 60, 0, 168),
        };

    /// <summary>Domain events this feature turns into notifications. Grows as handlers land; the architecture test checks each has a handler.</summary>
    public static IReadOnlyList<Type> HandledEvents { get; } =
    [
        typeof(GiftCodePublished),
        typeof(GiftCodeExpiringSoon),
        typeof(EventScheduled),
        typeof(EventStartingSoon),
        typeof(LineupPublished),
        typeof(BearHuntResultsSaved),
        typeof(RemovalRequested),
        typeof(ClaimDecided),
    ];

    private const string MovesLater = "Handler arrives with the S6 PR that owns account notices.";

    /// <summary>
    /// Domain events with no notification (yet), each naming where it goes. A class implementing <c>IDomainEvent</c> that is in neither list
    /// fails <c>NotificationCatalogTests</c>, so a new event cannot be forgotten.
    /// </summary>
    public static IReadOnlyDictionary<Type, string> IgnoredEvents { get; } =
        new Dictionary<Type, string>
        {
            [typeof(GovernorLinked)] = MovesLater,
            [typeof(GovernorUnlinked)] = MovesLater,
            [typeof(GovernorVerified)] = MovesLater,
            [typeof(GovernorVerificationRevoked)] = "Handled by the Me snapshot cache; no user notice.",
            [typeof(UserLocaleChanged)] = "Handled by the Me snapshot cache; no notice.",
            [typeof(SiteSettingsChanged)] = "Handled by SettingsSnapshot and the caches that follow the site settings.",
            [typeof(SettingChanged)] = "Handled by the settings caches.",
            [typeof(NotificationDeliveryFailed)] = "Read by the owner's Needs-you feed (S8); no message of its own.",
            // Events from PRs that landed beside S6-1 in the Q1 batch 2 train; none carries a member notice yet.
            [typeof(Kingshot_Utils.Features.Schedule.ScheduleItemStartingSoon)] = "Schedule reminders (S2-5); their notice type comes with a later S6 PR.",
            [typeof(Kingshot_Utils.Features.Schedule.EventRescheduled)] = "Schedule moves (S2-5); a sign-up notice comes with a later S6 PR.",
            [typeof(Kingshot_Utils.Features.Schedule.KvkDayEnded)] = "Schedule bookkeeping (S2-5); no notice.",
            [typeof(Kingshot_Utils.Features.Schedule.UnmappedApiEventSeen)] = "Read by the owner's schedule-mapping page (S2-5); no notice.",
            [typeof(Kingshot_Utils.GameData.GameTableChanged)] = "Handled by the game-data cache (S2-7b); no notice.",
            [typeof(Kingshot_Utils.Features.Changelog.ChangelogEntryPublished)] = "Shown by the changelog dots (S3-d); no push.",
            [typeof(PlayerOptedOut)] = "Handled by the privacy caches and the change feed (S1-7, S4-a); no notice.",
            [typeof(PlayerOptOutReverted)] = "Handled by the privacy caches (S1-7); no notice.",
            [typeof(Kingshot_Utils.Features.Intel.Changes.ChangeEventRecorded)] = "Change feed (S4-a); watchlist notices come with a later S6 PR.",
            [typeof(Kingshot_Utils.Features.Eligibility.EligibilityRuleChanged)] = "Handled by the eligibility cache (S1-4); no notice.",
            // Events from the Q1 batch 3 train; their member notices come with later S6 PRs.
            [typeof(Kingshot_Utils.Features.Verification.VerificationAttemptPassed)] = "Rename check (S8-d); the verified notice is GovernorVerified's, a later S6 PR.",
            [typeof(Kingshot_Utils.Features.Verification.VerificationAttemptFailed)] = "Rename check (S8-d); the page shows the reason, no notice.",
            [typeof(Kingshot_Utils.Features.Verification.VerificationNeedsReview)] = "Rename check (S8-d); read by the owner's review queue, no member notice.",
            [typeof(Kingshot_Utils.Features.Verification.ClaimFiled)] = "Rename check (S8-d); read by the owner's claims queue, no member notice.",
            [typeof(Kingshot_Utils.Features.GiftCodes.Redeem.GiftCodeAutoClaimed)] = "Gift receipts (S7-i) show it on the codes page; a push comes with a later S6 PR.",
            [typeof(Kingshot_Utils.Features.Events.SignupPromoted)] = "Waitlist (S7-e); the promoted notice comes with a later S6 PR.",
            [typeof(Kingshot_Utils.Features.Events.SignupWaitlisted)] = "Waitlist (S7-e); the page shows the place, no notice.",
            [typeof(Kingshot_Utils.Features.Intel.Targets.TargetAlertRaised)] = "My targets (S4-h) shows the alert on its own page; a push comes with a later S6 PR.",
            [typeof(Kingshot_Utils.Features.Intel.Targets.TargetAdded)] = "My targets (S4-h) bookkeeping; no notice.",
            [typeof(Kingshot_Utils.Features.Intel.Targets.TargetRemoved)] = "My targets (S4-h) bookkeeping; no notice.",
        };

    public IReadOnlyList<NotificationType> Types => All;

    private static readonly IReadOnlyDictionary<string, NotificationType> Index = All.ToDictionary(t => t.Key, StringComparer.Ordinal);

    public NotificationType? Find(string key) => Index.GetValueOrDefault(key);
}
