namespace Kingshot_Utils.Features.Privacy;

public enum StoreKind
{
    Table,
    Cookie,
    BrowserKey,
    Log,
}

/// <summary>Whom a store holds something about. <see cref="Owner"/> is the site owner only (the owner's login and sessions).</summary>
public enum StoreAudience
{
    Everyone,
    SignedIn,
    TrackedPlayers,
    Owner,
}

/// <summary>The groups of the privacy page, in the order it shows them.</summary>
public static class StoreGroups
{
    public const string Account = "account",
        Browser = "browser",
        Players = "players",
        Logs = "logs",
        Activity = "activity";

    public static readonly IReadOnlyList<string> Order = [Account, Browser, Players, Logs, Activity];
}

/// <summary>
/// One place the site keeps something about a person. <see cref="RetentionRule"/> says how long, resolved against the live settings when a page renders:
/// <c>setting:RequestLogRetentionDays</c> (a site setting, 0 means until removed), <c>key:search.recents_retention_days</c> (a catalog setting, days),
/// <c>days:N</c>, <c>account</c>, <c>session</c>, <c>browser</c>, <c>until-removed</c>, <c>text:Name</c> (a sentence in <c>Privacy.Retention.Text.Name</c>).
/// Its words come from the resources <c>Privacy.Store.{Key}.Name</c>, <c>.What</c>, <c>.Why</c> and <c>.Remove</c> in every language.
/// </summary>
/// <param name="Names">The real names for a browser store: the cookie names (a trailing <c>*</c> is a prefix) or storage keys. A source scan checks every name the code uses is here.</param>
public sealed record StoreDescriptor(
    string Key,
    StoreKind Kind,
    StoreAudience Audience,
    string Group,
    string RetentionRule,
    bool UserClearable = false,
    bool InExport = false,
    IReadOnlyList<string>? Names = null
)
{
    public const string AccountRule = "account",
        SessionRule = "session",
        BrowserRule = "browser",
        UntilRemoved = "until-removed";

    public static string Setting(string property) => "setting:" + property;

    public static string CatalogKey(string key) => "key:" + key;
}

/// <summary>A table that holds nothing about a person, with the reason (for the maintainer; the test reads it).</summary>
public sealed record NotPersonalStore(string Table, string Reason);

/// <summary>
/// Every store that holds anything about a person, in one list the privacy pages are generated from. A test reads the schema and the code
/// (cookies, local and session storage) and fails when something is in neither this list nor <see cref="NotPersonal"/>, so the page cannot go stale.
/// A feature that adds a store adds its descriptor, its four texts in every resx and, when the user may clear it, an <see cref="IPrivacyStore"/>.
/// </summary>
public static class PrivacyCatalog
{
    private const StoreKind T = StoreKind.Table,
        L = StoreKind.Log,
        C = StoreKind.Cookie,
        B = StoreKind.BrowserKey;
    private const StoreAudience Me = StoreAudience.SignedIn,
        Anyone = StoreAudience.Everyone,
        Tracked = StoreAudience.TrackedPlayers,
        Owner = StoreAudience.Owner;

    private static StoreDescriptor Table(string key, StoreAudience who, string group, string rule, bool clearable = false) =>
        new(key, T, who, group, rule, clearable);

    private static StoreDescriptor Browser(string key, StoreKind kind, string rule, params string[] names) =>
        new(key, kind, Anyone, StoreGroups.Browser, rule, Names: names);

    private static readonly string A = StoreDescriptor.AccountRule,
        Until = StoreDescriptor.UntilRemoved;

    private static readonly IReadOnlyList<StoreDescriptor> Declared =
    [
        // ---- account
        Table("users", Me, StoreGroups.Account, A),
        Table("user_logins", Me, StoreGroups.Account, A),
        Table("user_roles", Me, StoreGroups.Account, A),
        Table("user_plans", Me, StoreGroups.Account, A),
        Table("user_preference", Me, StoreGroups.Account, A),
        Table("user_locale", Me, StoreGroups.Account, A),
        Table("user_passwords", Me, StoreGroups.Account, A),
        Table("password_links", Me, StoreGroups.Account, "text:PasswordLink"),
        Table("governor_links", Me, StoreGroups.Account, A),
        Table("governor_verifications", Me, StoreGroups.Account, A),
        Table("governor_claims", Me, StoreGroups.Account, A),
        Table("verification_attempts", Me, StoreGroups.Account, StoreDescriptor.CatalogKey("verify.attempt.keep_days")),
        Table("verification_checks", Me, StoreGroups.Account, "text:WithAttempt"),
        Table("verification_images", Me, StoreGroups.Account, "text:ImagesDeleted"),
        Table("advisor_accounts", Me, StoreGroups.Account, A),
        Table("admin_credentials", Owner, StoreGroups.Account, Until),
        Table("view_as_sessions", Owner, StoreGroups.Account, Until),
        // ---- browser
        Browser("cookie_user", C, "days:30", ".KingshotUtils.User"),
        Browser("cookie_external", C, "text:ExternalCookie", ".KingshotUtils.External"),
        Browser("cookie_admin", C, "text:AdminCookie", ".KingshotUtils.Admin") with
        {
            Audience = Owner,
        },
        Browser("cookie_culture", C, "days:365", ".AspNetCore.Culture"),
        Browser("cookie_locale_checked", C, SessionRuleValue, "ku_locale_checked"),
        Browser("cookie_view_as", C, SessionRuleValue, ".KingshotUtils.ViewAs", ".KingshotUtils.ViewAsEnded") with
        {
            Audience = Owner,
        },
        Browser("cookie_theme", C, "days:365", "k_theme"),
        Browser("cookie_lowdata", C, "days:365", "k_lowdata"),
        Browser("cookie_seen", C, "days:365", "kc_seen"),
        Browser("cookie_last", C, StoreDescriptor.Setting("RecallDays"), "kc_last"),
        Browser("cookie_signup", C, "text:SignupCookie", "ks_sv_*", "ks_su_*"),
        Browser("cookie_antiforgery", C, SessionRuleValue, ".AspNetCore.Antiforgery.*"),
        Browser("key_device_hint", B, StoreDescriptor.BrowserRule, "ku.me.governor") with
        {
            UserClearable = true,
        },
        Browser("key_recents", B, StoreDescriptor.BrowserRule, "kc.recents.v1") with
        {
            UserClearable = true,
        },
        Browser("key_strip_hidden", B, StoreDescriptor.BrowserRule, "ks_strip_hidden"),
        Browser("key_feedback_answered", B, StoreDescriptor.BrowserRule, "kc.feedback.v1"),
        Browser("key_session_guards", B, StoreDescriptor.SessionRule, "ks-auto-reload:*", "k-cd-reload:*", "ku.me.tz"),
        Browser("cache_static", B, StoreDescriptor.BrowserRule, "static-*"),
        // ---- players
        Table("stored_resources", Tracked, StoreGroups.Players, Until),
        Table("search_players", Tracked, StoreGroups.Players, Until),
        Table("search_alliances", Tracked, StoreGroups.Players, Until),
        Table("player_snapshots", Tracked, StoreGroups.Players, StoreDescriptor.Setting("SnapshotRetentionDays")),
        Table("alliance_snapshots", Tracked, StoreGroups.Players, StoreDescriptor.Setting("SnapshotRetentionDays")),
        Table("alliance_roster_days", Tracked, StoreGroups.Players, StoreDescriptor.CatalogKey("history.roster_days")),
        Table("kingdom_snapshots", Tracked, StoreGroups.Players, StoreDescriptor.Setting("SnapshotRetentionDays")),
        Table("kvk_matchups", Tracked, StoreGroups.Players, Until),
        Table("player_troops", Tracked, StoreGroups.Players, Until),
        Table("transfer_moves", Tracked, StoreGroups.Players, "text:TransferMonths"),
        Table("change_events", Tracked, StoreGroups.Players, Until),
        Table("player_removals", Tracked, StoreGroups.Players, Until),
        Table("player_removal_requests", Tracked, StoreGroups.Players, StoreDescriptor.CatalogKey("privacy.removal.receipt_keep_days")),
        // ---- logs
        new("request_log", L, Anyone, StoreGroups.Logs, StoreDescriptor.Setting("RequestLogRetentionDays")),
        new("site_requests", L, Anyone, StoreGroups.Logs, StoreDescriptor.Setting("SiteRequestLogRetentionDays")),
        new("error_log", L, Anyone, StoreGroups.Logs, StoreDescriptor.Setting("ErrorLogRetentionDays")),
        new("app_log", L, Anyone, StoreGroups.Logs, StoreDescriptor.Setting("AppLogRetentionDays")),
        new("audit_log", L, Owner, StoreGroups.Logs, StoreDescriptor.Setting("AuditLogRetentionDays")),
        new("api_calls", L, Anyone, StoreGroups.Logs, StoreDescriptor.Setting("ApiCallLogRetentionDays")),
        new("login_failures", L, Anyone, StoreGroups.Logs, "text:LoginFailures"),
        new("ip_blocks", L, Anyone, StoreGroups.Logs, "text:IpBlocks"),
        // ---- activity (things you do)
        Table("watchlist", Me, StoreGroups.Activity, Until),
        Table("gift_code_players", Tracked, StoreGroups.Activity, Until),
        Table("gift_code_redemptions", Tracked, StoreGroups.Activity, Until),
        Table("gift_receipt_seen", Me, StoreGroups.Activity, A),
        Table("claim_runs", Me, StoreGroups.Activity, Until),
        Table("claim_run_codes", Me, StoreGroups.Activity, "text:WithRun"),
        Table("event_signups", Tracked, StoreGroups.Activity, Until),
        Table("event_lineup_slots", Tracked, StoreGroups.Activity, Until),
        Table("bear_hunt_entries", Tracked, StoreGroups.Activity, Until),
        Table("refresh_log", Me, StoreGroups.Activity, StoreDescriptor.Setting("RefreshLogRetentionDays"), clearable: true),
        Table("user_recent_search", Me, StoreGroups.Activity, StoreDescriptor.CatalogKey("search.recents_retention_days"), clearable: true),
        Table("user_nav_seen", Me, StoreGroups.Activity, A, clearable: true),
        Table("user_home_visit", Me, StoreGroups.Activity, A, clearable: true),
        Table("user_targets", Me, StoreGroups.Activity, A),
        Table("user_target_groups", Me, StoreGroups.Activity, A),
        Table("target_alerts", Me, StoreGroups.Activity, StoreDescriptor.CatalogKey("targets.alerts_keep_days")),
        Table("notification_message", Me, StoreGroups.Activity, StoreDescriptor.CatalogKey("notify.inbox.retention_days")),
        Table("notification_delivery", Me, StoreGroups.Activity, StoreDescriptor.CatalogKey("notify.log.retention_days")),
        Table("notification_pref", Me, StoreGroups.Activity, A),
        Table("notification_user_settings", Me, StoreGroups.Activity, A),
        Table("push_subscription", Me, StoreGroups.Activity, A),
        Table("user_feedback", Me, StoreGroups.Activity, StoreDescriptor.CatalogKey("feedback.notes.keep_days")),
    ];

    private const string SessionRuleValue = StoreDescriptor.SessionRule;

    /// <summary>Every descriptor, in the order the page shows them (groups in <see cref="StoreGroups.Order"/>, then the order above).</summary>
    public static IReadOnlyList<StoreDescriptor> All { get; } =
        StoreGroups.Order.SelectMany(g => Declared.Where(d => d.Group == g)).ToList();

    public static StoreDescriptor? Find(string key) => All.FirstOrDefault(d => d.Key == key);

    /// <summary>The table names the catalog describes (cookies and browser keys left out).</summary>
    public static IReadOnlySet<string> Tables { get; } =
        All.Where(d => d.Kind is StoreKind.Table or StoreKind.Log).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);

    /// <summary>Every cookie name, cookie prefix (a trailing <c>*</c>) and storage key the catalog describes.</summary>
    public static IReadOnlySet<string> BrowserNames { get; } =
        All.Where(d => d.Names is not null).SelectMany(d => d.Names!).ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// Tables that hold nothing about a person. The reason says why (game data that is public, site setup, counters with no identity). A table that
    /// is in neither this list nor <see cref="All"/> fails the build, so a new table is always looked at.
    /// </summary>
    public static IReadOnlyList<NotPersonalStore> NotPersonal { get; } =
    [
        new("images", "A cache of public game pictures (avatars and icons) by hash; no link to who looked at them."),
        new("feature_acceptance", "The owner's acceptance date per feature and language (the switch-on ledger); no user is stored."),
        new("feature_use", "Weekly page-view totals per feature, language and role; counters only, no user, IP or path."),
        new("verdict_feedback_daily", "Useful and not-useful counters per day, page kind, verdict kind and language; no user, IP, name or id."),
        new("crawl_queue", "The work list of public game pages to fetch; keys only."),
        new("crawl_state", "Progress counters of the crawler."),
        new("crawl_calls", "Counts of crawler calls; no visitor."),
        new("data_protection_keys", "The key ring that protects cookies; secrets of the site, nothing about a person."),
        new("site_settings", "The owner's site settings."),
        new("app_settings", "The owner's catalog settings."),
        new("feature_access", "Which audience may open which feature."),
        new("app_flags", "On and off switches."),
        new("roles", "The role names."),
        new("plans", "The plan definitions; who holds a plan is in user_plans."),
        new("event_types", "The kinds of event the owner offers."),
        new("events", "Scheduled in-game events (time, type, note); who signed up is in event_signups."),
        new("gift_codes", "Public gift codes."),
        new("gift_code_sources", "Where the site looks for gift codes."),
        new("gift_code_runs", "Totals of each code-finding run."),
        new("gift_redeem_state", "One row: the redeem queue's pause state."),
        new("alliance_accent", "The colour an alliance's pages wear (the owner sets it)."),
        new("alliance_roster_complete", "A flag that a day's roster was fully read (alliance id and day)."),
        new("job_status", "When each background job last ran."),
        new("data_reset_state", "Progress of the owner's data wipe."),
        new("search_rebuild_state", "Progress of the search rebuild."),
        new("changelog_entries", "What's-new notes the owner writes."),
        new("admin_queue_snoozes", "Which Needs you items the owner snoozed."),
        new("auth_providers", "Sign-in provider settings; the secret is encrypted and never shown."),
        new("api_keys", "The owner's MightPulse keys, encrypted."),
        new("api_key_accounts", "The Discord account names that own the keys (the owner's)."),
        new("quota_plan_days", "Planned and observed API calls per day and consumer; no visitor."),
        new("resource_views", "Page views counted per resource and hour; no visitor."),
        new("insight_baselines", "Medians and quantiles per kingdom; no player."),
        new("manager_switches", "The owner's switches for the manager role."),
        new("transfer_windows", "The recorded kingdom transfers: month, name and dates; no player."),
        new("transfer_groups", "Which kingdom numbers each transfer group holds and when it was read; no player."),
        new("transfer_loads", "Which kingdoms' transfers were read, when and with what result; no player and no visitor."),
        new("eligibility_rules", "Who may use an action (rules the owner sets)."),
        new("schedule_mappings", "The owner's rules that turn schedule rows into events."),
        new("schedule_unmapped", "Schedule row names the rules did not match."),
        new("schedule_reminders_sent", "Which schedule reminders went out; no person."),
        new("bear_hunts", "Bear Hunt times, trap and note; who joined is in bear_hunt_entries."),
        new("game_tables", "The owner's game data tables."),
        new("game_rows", "The owner's game data rows."),
        new("game_row_history", "Edit history of the owner's game data rows."),
        new("notification_template", "The owner's wording for each notification."),
    ];

    /// <summary>Tables a migration creates that the schema test never sees (the migration log itself).</summary>
    public static IReadOnlySet<string> Ignored { get; } = new HashSet<string>(StringComparer.Ordinal) { "schema_migrations" };
}
