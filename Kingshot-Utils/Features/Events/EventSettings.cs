using System.Text.RegularExpressions;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Events;

/// <summary>Sign-up and calendar settings that were constants in code (S2-2).</summary>
public static partial class EventSettings
{
    public const string Group = "events";
    public const string ScheduleGroup = "schedule";
    public const string GameGroup = "game";

    public static readonly SettingKey<int> SignupHorizonDays = new("events.signup_horizon_days");
    public static readonly SettingKey<int> ScheduleMaxItems = new("schedule.max_items");
    public static readonly SettingKey<int> ScheduleWindowDaysMax = new("schedule.window_days_max");

    /// <summary>The troop types in order: the sign-up troop question and its report columns. Each needs a <c>Signups.Troop.{type}</c> text.</summary>
    public static readonly SettingKey<IReadOnlyList<string>> TroopTypes = new("game.troop_types");

    [GeneratedRegex("^[a-z][a-z0-9_]{1,19}$")]
    private static partial Regex TypeShape();

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        SweepDefs.Int(SignupHorizonDays.Key, 60, Group, 7, 365, "days"),
        SweepDefs.Int(ScheduleMaxItems.Key, 30, ScheduleGroup, 5, 200),
        SweepDefs.Int(ScheduleWindowDaysMax.Key, 60, ScheduleGroup, 1, 120, "days"),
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
    ];
}
