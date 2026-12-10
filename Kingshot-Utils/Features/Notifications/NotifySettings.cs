using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Notifications;

/// <summary>
/// The catalog settings of the notifier core (spec section 8). Groups: <see cref="ChannelsGroup"/> (the Channels admin page's form),
/// <see cref="ChannelSwitchGroup"/> (one switch per channel, posted from the channel cards), <see cref="AlertsGroup"/> (global alert
/// rules on the Alert types page) and <see cref="TypesGroup"/> (the per-type table, <c>notify.type.&lt;key&gt;.&lt;field&gt;</c>).
/// </summary>
public static class NotifySettings
{
    public const string ChannelsGroup = "notifications";
    public const string ChannelSwitchGroup = "notifychannels";
    public const string AlertsGroup = "notifyalerts";
    public const string TypesGroup = "notifytypes";

    /// <summary>Web push (S6-4): the Web push admin page's form. The VAPID private key is a Sensitive setting, so the form never shows it.</summary>
    public const string PushGroup = "notifypush";

    public static readonly SettingKey<bool> Enabled = new("notify.enabled");
    public static readonly SettingKey<bool> FanoutJobEnabled = new("notify.jobs.fanout.enabled");
    public static readonly SettingKey<bool> DeliveryJobEnabled = new("notify.jobs.delivery.enabled");
    public static readonly SettingKey<bool> RetentionJobEnabled = new("notify.jobs.retention.enabled");
    public static readonly SettingKey<bool> CodeExpiringJobEnabled = new("notify.jobs.code_expiring.enabled");
    public static readonly SettingKey<int> CodeExpiringTickMinutes = new("notify.code_expiring.tick_minutes");
    public static readonly SettingKey<IReadOnlyList<int>> CodeExpiringLeadHours = new("notify.code_expiring.lead_hours");
    public static readonly SettingKey<bool> EventNewIncludeRuleCreated = new("notify.event_new.include_rule_created");
    public static readonly SettingKey<int> LogPageSize = new("notify.log.page_size");
    public static readonly SettingKey<int> LogExportMaxRows = new("notify.log.export_max_rows");
    public static readonly SettingKey<int> FanoutTickSeconds = new("notify.fanout.tick_seconds");
    public static readonly SettingKey<int> DeliveryTickSeconds = new("notify.delivery.tick_seconds");
    public static readonly SettingKey<int> RetentionTickMinutes = new("notify.retention.tick_minutes");
    public static readonly SettingKey<int> FanoutBatch = new("notify.fanout.batch");
    public static readonly SettingKey<int> FanoutPageSize = new("notify.fanout.page_size");
    public static readonly SettingKey<int> FanoutInAppActiveDays = new("notify.fanout.inapp_active_days");
    public static readonly SettingKey<int> DeliveryBatch = new("notify.delivery.batch");
    public static readonly SettingKey<int> HttpTimeoutSeconds = new("notify.http.timeout_seconds");
    public static readonly SettingKey<int> RetryMaxAttempts = new("notify.retry.max_attempts");
    public static readonly SettingKey<IReadOnlyList<int>> RetryDelaysMinutes = new("notify.retry.delays_minutes");
    public static readonly SettingKey<int> InboxRetentionDays = new("notify.inbox.retention_days");
    public static readonly SettingKey<int> InboxPageSize = new("notify.inbox.page_size");
    public static readonly SettingKey<int> InboxCountCacheSeconds = new("notify.inbox.count_cache_seconds");
    public static readonly SettingKey<int> LogRetentionDays = new("notify.log.retention_days");
    public static readonly SettingKey<int> RetentionBatchSize = new("notify.retention.batch_size");
    public static readonly SettingKey<int> GiftCodeReconcileMinutes = new("notify.giftcode.reconcile_minutes");
    public static readonly SettingKey<bool> GiftCodeSuppressWhenAutoClaim = new("notify.giftcode.suppress_when_auto_claim");
    public static readonly SettingKey<int> BatchMaxItems = new("notify.batch.max_items");
    public static readonly SettingKey<TimeOnly> QuietDefaultStart = new("notify.quiet.default_start");
    public static readonly SettingKey<TimeOnly> QuietDefaultEnd = new("notify.quiet.default_end");

    public static readonly SettingKey<string> PushVapidPublic = new("notify.push.vapid_public_key");
    public static readonly SettingKey<string> PushVapidPrivate = new("notify.push.vapid_private_key_protected");
    public static readonly SettingKey<string> PushVapidSubject = new("notify.push.vapid_subject");
    public static readonly SettingKey<IReadOnlyList<string>> PushAllowedHosts = new("notify.push.allowed_hosts");
    public static readonly SettingKey<int> PushMaxPerUser = new("notify.push.max_per_user");
    public static readonly SettingKey<int> PushSubscribePerHour = new("notify.push.subscribe_per_hour");
    public static readonly SettingKey<int> PushMaxTtlSeconds = new("notify.push.max_ttl_seconds");
    public static readonly SettingKey<string> PushUrgency = new("notify.push.urgency");
    public static readonly SettingKey<int> PushMaxTitle = new("notify.push.max_title");
    public static readonly SettingKey<int> PushMaxBody = new("notify.push.max_body");
    public static readonly SettingKey<bool> PushHideDetailsDefault = new("notify.push.hide_details_default");
    public static readonly SettingKey<int> PushTestCooldownSeconds = new("notify.push.test_cooldown_seconds");
    public static readonly SettingKey<int> PushJwtHours = new("notify.push.jwt_hours");
    public static readonly SettingKey<int> PushMaxEndpointLength = new("notify.push.max_endpoint_length");

    /// <summary>The VAPID subject must be empty (the site's own address is used) or a <c>mailto:</c> or <c>https:</c> address.</summary>
    private static string? VapidSubjectProblem(object value) =>
        value is string { Length: > 0 } s && !s.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase) && !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? "Notify.Error.VapidSubject"
            : null;

    /// <summary>The owner's switch of a channel (<c>notify.channel.&lt;key&gt;.enabled</c>).</summary>
    public static string ChannelSwitch(string channelKey) => $"notify.channel.{channelKey}.enabled";

    /// <summary>The push-style daily cap of a channel, when one is defined (<c>notify.cap.&lt;key&gt;.per_user_per_day</c>).</summary>
    public static string CapKey(string channelKey) => $"notify.cap.{channelKey}.per_user_per_day";

    /// <summary>The fields of a type's settings, in the order the admin table shows them.</summary>
    public static class Fields
    {
        public const string Enabled = "enabled";
        public const string DefaultInApp = "default.inapp";
        public const string DefaultPush = "default.push";
        public const string BatchSeconds = "batch_seconds";
        public const string DedupeMinutes = "dedupe_minutes";
        public const string TtlHours = "ttl_hours";
        public const string IgnoresQuiet = "ignores_quiet";
        public const string AllowsTargets = "allows_targets";
        public const string Priority = "priority";

        public static readonly IReadOnlyList<string> All =
        [
            Enabled,
            DefaultInApp,
            DefaultPush,
            AllowsTargets,
            BatchSeconds,
            DedupeMinutes,
            TtlHours,
            IgnoresQuiet,
            Priority,
        ];
    }

    public static string TypeKey(string typeKey, string field) => $"notify.type.{typeKey}.{field}";

    /// <summary>Resource key of a field's label (and, with <c>.Help</c>, its help), shared by every type.</summary>
    public static string FieldLabel(string field) => "Notify.Field." + field.Replace('.', '_');

    private static SettingDef Def(
        string key,
        SettingType type,
        object def,
        string group,
        string name,
        double? min = null,
        double? max = null,
        string? unit = null
    ) => new(key, type, def, group, $"Notify.Setting.{name}", $"Notify.Setting.{name}.Help", min, max, Unit: unit);

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions()
    {
        // The Channels page.
        yield return Def("notify.enabled", SettingType.Bool, true, ChannelsGroup, "Enabled");
        yield return Def("notify.jobs.fanout.enabled", SettingType.Bool, true, ChannelsGroup, "JobFanout");
        yield return Def("notify.jobs.delivery.enabled", SettingType.Bool, true, ChannelsGroup, "JobDelivery");
        yield return Def("notify.jobs.retention.enabled", SettingType.Bool, true, ChannelsGroup, "JobRetention");
        yield return Def("notify.fanout.tick_seconds", SettingType.Int, 5, ChannelsGroup, "FanoutTick", 1, 60, "s");
        yield return Def("notify.delivery.tick_seconds", SettingType.Int, 5, ChannelsGroup, "DeliveryTick", 1, 60, "s");
        yield return Def("notify.retention.tick_minutes", SettingType.Int, 60, ChannelsGroup, "RetentionTick", 1, 1440, "min");
        yield return Def("notify.fanout.batch", SettingType.Int, 20, ChannelsGroup, "FanoutBatch", 1, 200);
        yield return Def("notify.fanout.page_size", SettingType.Int, 500, ChannelsGroup, "FanoutPageSize", 50, 5000);
        yield return Def("notify.fanout.inapp_active_days", SettingType.Int, 45, ChannelsGroup, "InAppActiveDays", 0, 365, "days");
        yield return Def("notify.delivery.batch", SettingType.Int, 200, ChannelsGroup, "DeliveryBatch", 10, 2000);
        yield return Def("notify.http.timeout_seconds", SettingType.Int, 10, ChannelsGroup, "HttpTimeout", 2, 60, "s");
        yield return Def("notify.retry.max_attempts", SettingType.Int, 4, ChannelsGroup, "RetryMax", 1, 10);
        yield return new SettingDef(
            "notify.retry.delays_minutes",
            SettingType.IntList,
            (IReadOnlyList<int>)[1, 5, 30],
            ChannelsGroup,
            "Notify.Setting.RetryDelays",
            "Notify.Setting.RetryDelays.Help",
            Min: 1,
            Max: 1440,
            Unit: "min"
        );
        yield return Def("notify.cap.push.per_user_per_day", SettingType.Int, 20, ChannelsGroup, "CapPush", 0, 500);
        yield return Def("notify.inbox.retention_days", SettingType.Int, 30, ChannelsGroup, "InboxRetention", 1, 365, "days");
        yield return Def("notify.inbox.page_size", SettingType.Int, 20, ChannelsGroup, "InboxPageSize", 5, 100);
        yield return Def("notify.inbox.count_cache_seconds", SettingType.Int, 30, ChannelsGroup, "InboxCountCache", 0, 600, "s");
        yield return Def("notify.log.retention_days", SettingType.Int, 14, ChannelsGroup, "LogRetention", 1, 90, "days");
        yield return Def("notify.retention.batch_size", SettingType.Int, 1000, ChannelsGroup, "RetentionBatch", 100, 10000);
        yield return Def("notify.jobs.code_expiring.enabled", SettingType.Bool, true, ChannelsGroup, "JobCodeExpiring");
        yield return Def("notify.code_expiring.tick_minutes", SettingType.Int, 10, ChannelsGroup, "CodeExpiringTick", 1, 1440, "min");
        yield return Def("notify.log.page_size", SettingType.Int, 50, ChannelsGroup, "LogPageSize", 10, 200);
        yield return Def("notify.log.export_max_rows", SettingType.Int, 10000, ChannelsGroup, "LogExportMax", 100, 100000);

        // Web push: keys, push services we accept, limits and the shape of the message (the Web push page).
        yield return Def("notify.push.vapid_public_key", SettingType.Text, "", PushGroup, "PushVapidPublic", 0, 200);
        yield return new SettingDef(
            "notify.push.vapid_private_key_protected",
            SettingType.Text,
            "",
            PushGroup,
            "Notify.Setting.PushVapidPrivate",
            "Notify.Setting.PushVapidPrivate.Help",
            0,
            800,
            Sensitive: true
        );
        yield return new SettingDef(
            "notify.push.vapid_subject",
            SettingType.Text,
            "",
            PushGroup,
            "Notify.Setting.PushVapidSubject",
            "Notify.Setting.PushVapidSubject.Help",
            0,
            200,
            Validate: VapidSubjectProblem
        );
        yield return new SettingDef(
            "notify.push.allowed_hosts",
            SettingType.TextList,
            (IReadOnlyList<string>)SensitivePaths.DefaultPushHosts,
            PushGroup,
            "Notify.Setting.PushAllowedHosts",
            "Notify.Setting.PushAllowedHosts.Help",
            1,
            30
        );
        yield return Def("notify.push.max_per_user", SettingType.Int, 5, PushGroup, "PushMaxPerUser", 1, 20);
        yield return Def("notify.push.subscribe_per_hour", SettingType.Int, 20, PushGroup, "PushSubscribePerHour", 1, 200);
        yield return Def("notify.push.test_cooldown_seconds", SettingType.Int, 60, PushGroup, "PushTestCooldown", 0, 3600, "s");
        yield return Def("notify.push.max_ttl_seconds", SettingType.Int, 86400, PushGroup, "PushMaxTtl", 60, 2419200, "s");
        yield return new SettingDef(
            "notify.push.urgency",
            SettingType.Enum,
            "normal",
            PushGroup,
            "Notify.Setting.PushUrgency",
            "Notify.Setting.PushUrgency.Help",
            Allowed: ["very-low", "low", "normal", "high"]
        );
        yield return Def("notify.push.max_title", SettingType.Int, 60, PushGroup, "PushMaxTitle", 20, 120);
        yield return Def("notify.push.max_body", SettingType.Int, 140, PushGroup, "PushMaxBody", 40, 400);
        yield return Def("notify.push.hide_details_default", SettingType.Bool, false, PushGroup, "PushHideDetails");
        yield return Def("notify.push.jwt_hours", SettingType.Int, 12, PushGroup, "PushJwtHours", 1, 24, "h");
        yield return Def("notify.push.max_endpoint_length", SettingType.Int, 2000, PushGroup, "PushMaxEndpoint", 200, 4000);

        // One switch per channel; the Channels page posts each from its card.
        yield return Def("notify.channel.inapp.enabled", SettingType.Bool, true, ChannelSwitchGroup, "ChannelInApp");
        yield return Def("notify.channel.push.enabled", SettingType.Bool, false, ChannelSwitchGroup, "ChannelPush");
        yield return Def("notify.channel.discord_webhook.enabled", SettingType.Bool, true, ChannelSwitchGroup, "ChannelDiscordWebhook");

        // Global alert rules (Alert types page).
        yield return Def("notify.giftcode.reconcile_minutes", SettingType.Int, 60, AlertsGroup, "GiftReconcile", 0, 1440, "min");
        yield return Def("notify.giftcode.suppress_when_auto_claim", SettingType.Bool, true, AlertsGroup, "GiftSuppress");
        yield return Def("notify.event_new.include_rule_created", SettingType.Bool, false, AlertsGroup, "EventNewRule");
        yield return new SettingDef(
            "notify.code_expiring.lead_hours",
            SettingType.IntList,
            (IReadOnlyList<int>)[6],
            AlertsGroup,
            "Notify.Setting.CodeExpiringLead",
            "Notify.Setting.CodeExpiringLead.Help",
            Min: 1,
            Max: 720,
            Unit: "h"
        );
        yield return Def("notify.batch.max_items", SettingType.Int, 5, AlertsGroup, "BatchMaxItems", 1, 20);
        yield return Def("notify.quiet.default_start", SettingType.TimeOfDay, new TimeOnly(23, 0), AlertsGroup, "QuietStart");
        yield return Def("notify.quiet.default_end", SettingType.TimeOfDay, new TimeOnly(7, 0), AlertsGroup, "QuietEnd");

        // The per-type table: nine settings per type, seeded from NotificationCatalog.Defaults.
        foreach (var type in NotificationCatalog.All)
        {
            var d = NotificationCatalog.Defaults[type.Key];
            SettingDef Make(string field, SettingType t, object v, double? lo = null, double? hi = null, string? unit = null) =>
                new(TypeKey(type.Key, field), t, v, TypesGroup, FieldLabel(field), FieldLabel(field) + ".Help", lo, hi, Unit: unit);
            yield return Make(Fields.Enabled, SettingType.Bool, d.Enabled);
            yield return Make(Fields.DefaultInApp, SettingType.Bool, d.InApp);
            yield return Make(Fields.DefaultPush, SettingType.Bool, d.Push);
            yield return Make(Fields.AllowsTargets, SettingType.Bool, d.Targets);
            yield return Make(Fields.BatchSeconds, SettingType.Int, d.BatchSeconds, 0, 3600, "s");
            yield return Make(Fields.DedupeMinutes, SettingType.Int, d.DedupeMinutes, 0, 10080, "min");
            yield return Make(Fields.TtlHours, SettingType.Int, d.TtlHours, 1, 720, "h");
            yield return Make(Fields.IgnoresQuiet, SettingType.Bool, d.IgnoresQuiet);
            yield return Make(Fields.Priority, SettingType.Int, d.Priority, 0, 9);
        }
    }
}

/// <summary>One type's settings as read together.</summary>
public sealed record TypeConfig(
    bool Enabled,
    bool DefaultInApp,
    bool DefaultPush,
    bool AllowsTargets,
    int BatchSeconds,
    int DedupeMinutes,
    int TtlHours,
    bool IgnoresQuiet,
    int Priority
)
{
    /// <summary>The type's admin default for a channel; a channel the table has no column for (email, bots) defaults to off.</summary>
    public bool DefaultFor(string channelKey) =>
        channelKey switch
        {
            ChannelKeys.InApp => DefaultInApp,
            ChannelKeys.Push => DefaultPush,
            _ => false,
        };
}

/// <summary>Reads a type's nine settings in one go (the catalog store keeps them in memory, so this is cheap).</summary>
public sealed class NotifyTypeSettings(ISettings settings)
{
    public async Task<TypeConfig> GetAsync(string typeKey, CancellationToken ct = default)
    {
        static SettingKey<T> K<T>(string type, string field) => new(NotifySettings.TypeKey(type, field));
        var f = NotifySettings.Fields.Enabled;
        return new TypeConfig(
            await settings.GetAsync(K<bool>(typeKey, f), ct).ConfigureAwait(false),
            await settings.GetAsync(K<bool>(typeKey, NotifySettings.Fields.DefaultInApp), ct).ConfigureAwait(false),
            await settings.GetAsync(K<bool>(typeKey, NotifySettings.Fields.DefaultPush), ct).ConfigureAwait(false),
            await settings.GetAsync(K<bool>(typeKey, NotifySettings.Fields.AllowsTargets), ct).ConfigureAwait(false),
            await settings.GetAsync(K<int>(typeKey, NotifySettings.Fields.BatchSeconds), ct).ConfigureAwait(false),
            await settings.GetAsync(K<int>(typeKey, NotifySettings.Fields.DedupeMinutes), ct).ConfigureAwait(false),
            await settings.GetAsync(K<int>(typeKey, NotifySettings.Fields.TtlHours), ct).ConfigureAwait(false),
            await settings.GetAsync(K<bool>(typeKey, NotifySettings.Fields.IgnoresQuiet), ct).ConfigureAwait(false),
            await settings.GetAsync(K<int>(typeKey, NotifySettings.Fields.Priority), ct).ConfigureAwait(false)
        );
    }
}
