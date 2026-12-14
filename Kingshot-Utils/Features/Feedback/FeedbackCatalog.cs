using Kingshot_Utils.Features.Insights;

namespace Kingshot_Utils.Features.Feedback;

/// <summary>
/// The closed lists the "Was this useful?" counters accept. A vote for anything else is refused, so a stored row can never carry a name, an id
/// or a free-text key. <see cref="VerdictKeys"/> are the text keys of the verdicts the site draws (<c>Verdict.TextKey</c>: the kind of
/// verdict, no names or numbers); the fragments of a sentence (<c>Kvk.Verdict.When.*</c>, <c>.Prefix</c>, <c>.AsOf</c>, <c>.Estimate</c>) are not verdicts
/// and are not in the list. A test reads the source and fails when a verdict key is missing here.
/// </summary>
public static class FeedbackCatalog
{
    public const string Profile = "profile";
    public const string Kingdom = "kingdom";
    public const string Alliance = "alliance";
    public const string Kvk = "kvk";

    /// <summary>The page kinds that show a prompt.</summary>
    public static readonly IReadOnlyList<string> Surfaces = [Profile, Kingdom, Alliance, Kvk];

    private static readonly string[] Fixed =
    [
        "Insight.Rank.Alliance",
        "Insight.Pct.Outside",
        "Insight.Pct.Top",
        "Insight.Pct.Above",
        "Insight.Anomaly.Transfer",
        "Insight.Anomaly.Drop",
        "Insight.Anomaly.Jump",
        "Insight.Anomaly.Alliance",
        "Insight.Share",
        "Insight.Alliance.Strongest",
        "Insight.Alliance.Fastest",
        "Insight.Active",
        "Insight.Project.Pass",
        "Insight.Neighbours",
        "Insight.Kingdom.Active",
        "Insight.Kingdom.Concentration",
        "Insight.Compare.Even",
        "Insight.Compare.Favoured",
        "Kvk.Verdict.Lead",
        "Kvk.Verdict.Trail",
        "Kvk.Verdict.Level",
        "Kvk.Verdict.Started",
        "Kvk.Verdict.NotStarted",
        "Kvk.Verdict.Finished.Won",
        "Kvk.Verdict.Finished.Lost",
        "Kvk.Verdict.Finished.Tied",
        "Kvk.Verdict.Theme",
        "Kvk.Verdict.Next",
        "Kvk.Verdict.Need",
        "Kvk.Verdict.LeadingToday",
        "Kvk.Verdict.Pace.Short",
        "Kvk.Verdict.Pace.Ahead",
    ];

    /// <summary>Every verdict kind a person may rate: the fixed keys plus one trend key per <see cref="TrendLabel"/> (Unknown draws no verdict).</summary>
    public static readonly IReadOnlySet<string> VerdictKeys = Fixed
        .Concat(Enum.GetValues<TrendLabel>().Where(l => l != TrendLabel.Unknown).Select(l => "Insight.Trend." + l))
        .ToHashSet(StringComparer.Ordinal);

    public static bool IsKnown(string? surface, string? key) =>
        surface is not null && key is not null && Surfaces.Contains(surface, StringComparer.Ordinal) && VerdictKeys.Contains(key);

    /// <summary>
    /// The catalog setting keys an owner would change to make a verdict kind appear less often or at a better moment, or none when no setting fits.
    /// The admin report links the suggestion to the first one; the owner decides, nothing is changed automatically.
    /// </summary>
    public static IReadOnlyList<string> SettingsFor(string key) =>
        key switch
        {
            "Insight.Anomaly.Drop" or "Insight.Anomaly.Transfer" => ["insights.anomaly_drop_percent", "insights.anomaly_min_power"],
            "Insight.Anomaly.Jump" => ["insights.anomaly_jump_percent", "insights.anomaly_min_power_jump"],
            "Insight.Anomaly.Alliance" => ["insights.anomaly_alliance_percent"],
            "Insight.Pct.Top" or "Insight.Pct.Above" or "Insight.Pct.Outside" => ["insights.percentile_top_cutoff"],
            "Insight.Compare.Even" or "Insight.Compare.Favoured" => ["insights.even_fight_percent"],
            "Insight.Project.Pass" => ["insights.projection_max_days"],
            "Kvk.Verdict.Pace.Short" or "Kvk.Verdict.Pace.Ahead" => ["insights.kvk_min_elapsed_percent"],
            "Insight.Trend.Surging" => ["insights.trend.player.surge", "insights.trend.alliance.surge", "insights.trend.kingdom.surge"],
            "Insight.Trend.Growing" => ["insights.trend.player.grow", "insights.trend.alliance.grow", "insights.trend.kingdom.grow"],
            "Insight.Trend.Dropping" or "Insight.Trend.Stalling" => ["insights.trend.player.drop", "insights.trend.alliance.drop", "insights.trend.kingdom.drop"],
            _ => [],
        };
}
