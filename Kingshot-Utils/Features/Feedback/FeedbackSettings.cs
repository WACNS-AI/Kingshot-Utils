using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Feedback;

/// <summary>
/// The feedback settings (catalog group "feedback", shown on Admin &gt; Feedback and in All settings): the "Was this useful?" counters on verdict
/// lines and the notes members send from the footer "Feedback" link. Who may use each is the feature audience (<c>insights.feedback</c>,
/// <c>feedback.send</c>) on the Feature access page; nothing about the rules is hardcoded in the feature.
/// </summary>
public static class FeedbackSettings
{
    public const string Group = "feedback";

    public static readonly SettingKey<int> VerdictMinVotes = new("feedback.verdict.min_votes");
    public static readonly SettingKey<int> VerdictLowUsefulPercent = new("feedback.verdict.low_useful_percent");
    public static readonly SettingKey<int> VerdictWindowDays = new("feedback.verdict.window_days");
    public static readonly SettingKey<int> VerdictKeepDays = new("feedback.verdict.keep_days");
    public static readonly SettingKey<int> NotesMaxLength = new("feedback.notes.max_length");
    public static readonly SettingKey<int> NotesPerDay = new("feedback.notes.per_day");
    public static readonly SettingKey<int> NotesKeepDays = new("feedback.notes.keep_days");
    public static readonly SettingKey<int> NotesShown = new("feedback.notes.shown");

    [SettingDefinitions]
    public static IReadOnlyList<SettingDef> Definitions { get; } =
    [
        new("feedback.verdict.min_votes", SettingType.Int, 20, Group, "Feedback.Setting.VerdictMinVotes", "Feedback.Setting.VerdictMinVotesHelp", Min: 5, Max: 1000, Unit: "votes"),
        new("feedback.verdict.low_useful_percent", SettingType.Int, 40, Group, "Feedback.Setting.VerdictLowUsefulPercent", "Feedback.Setting.VerdictLowUsefulPercentHelp", Min: 1, Max: 90, Unit: "%"),
        new("feedback.verdict.window_days", SettingType.Int, 30, Group, "Feedback.Setting.VerdictWindowDays", "Feedback.Setting.VerdictWindowDaysHelp", Min: 7, Max: 365, Unit: "days"),
        new("feedback.verdict.keep_days", SettingType.Int, 180, Group, "Feedback.Setting.VerdictKeepDays", "Feedback.Setting.VerdictKeepDaysHelp", Min: 30, Max: 730, Unit: "days"),
        new("feedback.notes.max_length", SettingType.Int, 500, Group, "Feedback.Setting.NotesMaxLength", "Feedback.Setting.NotesMaxLengthHelp", Min: 50, Max: 2000, Unit: "characters"),
        new("feedback.notes.per_day", SettingType.Int, 5, Group, "Feedback.Setting.NotesPerDay", "Feedback.Setting.NotesPerDayHelp", Min: 1, Max: 50, Unit: "notes"),
        new("feedback.notes.keep_days", SettingType.Int, 365, Group, "Feedback.Setting.NotesKeepDays", "Feedback.Setting.NotesKeepDaysHelp", Min: 30, Max: 3650, Unit: "days"),
        new("feedback.notes.shown", SettingType.Int, 50, Group, "Feedback.Setting.NotesShown", "Feedback.Setting.NotesShownHelp", Min: 10, Max: 500, Unit: "notes"),
    ];
}

/// <summary>The feedback numbers, read once from the catalog's in-memory copy. <c>WindowDays</c> is the effective report window: never longer than the keep days.</summary>
public sealed record FeedbackOptions(int MinVotes, int LowUsefulPercent, int WindowDays, int VerdictKeepDays, int NotesMaxLength, int NotesPerDay, int NotesKeepDays, int NotesShown)
{
    public static FeedbackOptions From(ISettings s) =>
        new(
            s.Current(FeedbackSettings.VerdictMinVotes),
            s.Current(FeedbackSettings.VerdictLowUsefulPercent),
            // The purge deletes vote days older than keep_days, so a report window longer than that would claim days that no longer exist.
            Math.Min(s.Current(FeedbackSettings.VerdictWindowDays), s.Current(FeedbackSettings.VerdictKeepDays)),
            s.Current(FeedbackSettings.VerdictKeepDays),
            s.Current(FeedbackSettings.NotesMaxLength),
            s.Current(FeedbackSettings.NotesPerDay),
            s.Current(FeedbackSettings.NotesKeepDays),
            s.Current(FeedbackSettings.NotesShown)
        );
}
