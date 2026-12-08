using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Events;

/// <summary>One quick-pick chip of the availability picker: local hours <see cref="Start"/> (inclusive) to <see cref="End"/> (exclusive; ends at or before the start wrap past midnight).</summary>
public sealed record AvailabilityPreset(string Id, int Start, int End, IReadOnlyDictionary<string, string> Labels)
{
    public string Label(CultureInfo culture) => LocalizedText.Pick(Labels, culture) ?? Id;

    /// <summary>The local hours (0 to 23) the chip sets. A start of 0 with an end of 24 is the whole day.</summary>
    public IReadOnlyList<int> LocalHours()
    {
        var hours = new List<int>();
        var end = End <= Start ? End + 24 : End;
        for (var h = Start; h < end; h++)
            hours.Add(h % 24);
        return hours.Distinct().ToList();
    }
}

/// <summary>Catalog settings of the sign-up pages (group <c>events</c>, edited on /admin/events) and the sign-up and calendar settings that were constants in code (S2-2).</summary>
public static partial class EventSettings
{
    public const string Group = "events";
    public const string GameGroup = "game";

    public const int MaxPresets = 12;
    public const string PresetsInvalid = "Settings.Events.Presets.Invalid";

    public static readonly SettingKey<bool> QuickJoinEnabled = new("events.quick_join_enabled");
    public static readonly SettingKey<int> QuickJoinPrefillDays = new("events.quick_join_prefill_days");
    public static readonly SettingKey<string> AvailabilityGroupHours = new("events.availability_group_hours");
    public static readonly SettingKey<JsonElement> AvailabilityPresets = new("events.availability_presets");
    public static readonly SettingKey<int> EditCookieKeepDays = new("events.edit_cookie_keep_days");
    public static readonly SettingKey<int> SignupHorizonDays = new("events.signup_horizon_days");

    /// <summary>The troop types in order: the sign-up troop question and its report columns. Each needs a <c>Signups.Troop.{type}</c> text.</summary>
    public static readonly SettingKey<IReadOnlyList<string>> TroopTypes = new("game.troop_types");
    public static readonly SettingKey<int> MyPastDays = new("events.my_past_days");
    public static readonly SettingKey<bool> MySignupsAdoptCookies = new("events.my_signups_adopt_cookies");
    public static readonly SettingKey<string> WaitlistOrder = new("events.waitlist_order");
    public static readonly SettingKey<bool> WaitlistPromoteUntilStart = new("events.waitlist_promote_until_start");
    public static readonly SettingKey<int> WaitlistSweepMinutes = new("events.waitlist_sweep_minutes");

    /// <summary>Promotion order of the waitlist: the one who joined first, or the strongest player first.</summary>
    public const string OrderFirstCome = "first_come";

    public const string OrderStrongest = "strongest";
    public static readonly IReadOnlyList<string> WaitlistOrders = [OrderFirstCome, OrderStrongest];

    /// <summary>Group sizes the grid accepts: each divides 24, so blocks always fill the day.</summary>
    public static readonly IReadOnlyList<string> GroupHourChoices = ["1", "2", "3", "4", "6", "8", "12"];

    private const string DefaultPresetsJson = """
        [
          {"id":"morning","start":6,"end":12,"labels":{"en":"Morning 06-12","ar":"الصباح 06-12"}},
          {"id":"afternoon","start":12,"end":18,"labels":{"en":"Afternoon 12-18","ar":"بعد الظهر 12-18"}},
          {"id":"evening","start":18,"end":23,"labels":{"en":"Evening 18-23","ar":"المساء 18-23"}},
          {"id":"night","start":23,"end":6,"labels":{"en":"Night 23-06","ar":"الليل 23-06"}},
          {"id":"allday","start":0,"end":24,"labels":{"en":"All day","ar":"طوال اليوم"}}
        ]
        """;

    [GeneratedRegex("^[a-z][a-z0-9_]{1,19}$")]
    private static partial Regex TypeShape();

    public static JsonElement DefaultPresets() => JsonDocument.Parse(DefaultPresetsJson).RootElement.Clone();

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions =>
        [
            new SettingDef(
                QuickJoinEnabled.Key,
                SettingType.Bool,
                true,
                "events",
                "Settings.Events.QuickJoinEnabled",
                "Settings.Events.QuickJoinEnabledHelp"
            ),
            new SettingDef(
                QuickJoinPrefillDays.Key,
                SettingType.Int,
                180,
                "events",
                "Settings.Events.QuickJoinPrefillDays",
                "Settings.Events.QuickJoinPrefillDaysHelp",
                Min: 1,
                Max: 730,
                Unit: "d"
            ),
            new SettingDef(
                AvailabilityGroupHours.Key,
                SettingType.Enum,
                "4",
                "events",
                "Settings.Events.AvailabilityGroupHours",
                "Settings.Events.AvailabilityGroupHoursHelp",
                Allowed: GroupHourChoices,
                Unit: "h"
            ),
            new SettingDef(
                AvailabilityPresets.Key,
                SettingType.Json,
                DefaultPresets(),
                "events",
                "Settings.Events.AvailabilityPresets",
                "Settings.Events.AvailabilityPresetsHelp",
                Validate: value => TryParsePresets((JsonElement)value, out _) ? null : PresetsInvalid
            ),
            new SettingDef(
                EditCookieKeepDays.Key,
                SettingType.Int,
                30,
                "events",
                "Settings.Events.EditCookieKeepDays",
                "Settings.Events.EditCookieKeepDaysHelp",
                Min: 1,
                Max: 365,
                Unit: "d"
            ),
            // events.signup_horizon_days is defined once, by S2-2 (the sweep), not again by S7-d; schedule.max_items and
            // schedule.window_days_max are defined once, by S2-4 (ScheduleSettings).
            SweepDefs.Int(SignupHorizonDays.Key, 60, Group, 7, 365, "days"),
            SweepDefs.TextList(
                TroopTypes.Key,
                ["infantry", "cavalry", "archer"],
                GameGroup,
                1,
                6,
                v =>
                {
                    var list = (IReadOnlyList<string>)v;
                    if (list.Any(t => !TypeShape().IsMatch(t)))
                        return "Settings.Error.UnknownItem";
                    return list.Distinct(StringComparer.Ordinal).Count() == list.Count ? null : "Settings.Error.Repeated";
                }
            ),
            new SettingDef(
                MyPastDays.Key,
                SettingType.Int,
                90,
                "events",
                "Settings.Events.MyPastDays",
                "Settings.Events.MyPastDaysHelp",
                Min: 7,
                Max: 365,
                Unit: "d"
            ),
            new SettingDef(
                MySignupsAdoptCookies.Key,
                SettingType.Bool,
                true,
                "events",
                "Settings.Events.MySignupsAdoptCookies",
                "Settings.Events.MySignupsAdoptCookiesHelp"
            ),
            new SettingDef(
                WaitlistOrder.Key,
                SettingType.Enum,
                OrderFirstCome,
                "events",
                "Settings.Events.WaitlistOrder",
                "Settings.Events.WaitlistOrderHelp",
                Allowed: WaitlistOrders
            ),
            new SettingDef(
                WaitlistPromoteUntilStart.Key,
                SettingType.Bool,
                true,
                "events",
                "Settings.Events.WaitlistPromoteUntilStart",
                "Settings.Events.WaitlistPromoteUntilStartHelp"
            ),
            new SettingDef(
                WaitlistSweepMinutes.Key,
                SettingType.Int,
                5,
                "events",
                "Settings.Events.WaitlistSweepMinutes",
                "Settings.Events.WaitlistSweepMinutesHelp",
                Min: 1,
                Max: 60,
                Unit: "min"
            ),
        ];

    /// <summary>Reads the preset list; false when it is not an array of 1 to <see cref="MaxPresets"/> well-formed entries with an English label.</summary>
    public static bool TryParsePresets(JsonElement json, out IReadOnlyList<AvailabilityPreset> presets)
    {
        presets = [];
        if (json.ValueKind != JsonValueKind.Array)
            return false;
        var list = new List<AvailabilityPreset>();
        foreach (var item in json.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
                return false;
            if (!item.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(id.GetString()) || id.GetString()!.Length > 24)
                return false;
            if (!item.TryGetProperty("start", out var s) || s.ValueKind != JsonValueKind.Number || !s.TryGetInt32(out var start) || start is < 0 or > 23)
                return false;
            if (!item.TryGetProperty("end", out var e) || e.ValueKind != JsonValueKind.Number || !e.TryGetInt32(out var end) || end is < 0 or > 24 || end == start)
                return false;
            if (!item.TryGetProperty("labels", out var labels) || labels.ValueKind != JsonValueKind.Object)
                return false;
            var texts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var l in labels.EnumerateObject())
            {
                if (l.Value.ValueKind != JsonValueKind.String)
                    return false;
                var text = l.Value.GetString()!.Trim();
                if (text.Length > 40)
                    return false;
                if (text.Length > 0)
                    texts[l.Name] = text;
            }

            if (!texts.ContainsKey(LocalizedText.Fallback))
                return false;
            list.Add(new AvailabilityPreset(id.GetString()!.Trim(), start, end, texts));
        }

        if (list.Count is < 1 or > MaxPresets || list.Select(p => p.Id).Distinct(StringComparer.Ordinal).Count() != list.Count)
            return false;
        presets = list;
        return true;
    }

    /// <summary>The presets of the setting; the defaults when the stored value does not parse.</summary>
    public static IReadOnlyList<AvailabilityPreset> PresetsOf(JsonElement json) =>
        TryParsePresets(json, out var presets) ? presets : TryParsePresets(DefaultPresets(), out var fallback) ? fallback : [];
}
