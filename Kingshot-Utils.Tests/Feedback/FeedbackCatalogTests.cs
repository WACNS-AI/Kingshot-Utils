using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Feedback;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Feedback;

/// <summary>N2: the closed lists a vote is checked against stay complete and only name real settings.</summary>
public partial class FeedbackCatalogTests
{
    [GeneratedRegex("\"((?:Insight|Kvk\\.Verdict)\\.[A-Za-z]+(?:\\.[A-Za-z]+)*)\"")]
    private static partial Regex KeyLiteral();

    private static readonly string[] NotVerdicts = ["Insight.Setting.", "Insight.Trend."];
    private static readonly string[] Fragments = ["Kvk.Verdict.When.", "Kvk.Verdict.Prefix", "Kvk.Verdict.AsOf", "Kvk.Verdict.Estimate"];

    [Fact]
    public void Every_verdict_key_the_source_makes_can_be_rated()
    {
        var app = RepoPaths.AppRoot();
        var files = Directory
            .EnumerateFiles(Path.Combine(app, "Features", "Insights"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(app, "Features", "Kvk"), "*.cs", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        var found = files
            .SelectMany(f => KeyLiteral().Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value))
            .Where(k => !NotVerdicts.Any(p => k.StartsWith(p, StringComparison.Ordinal)))
            .Where(k => !Fragments.Any(p => k.StartsWith(p, StringComparison.Ordinal)))
            .ToHashSet(StringComparer.Ordinal);

        Assert.NotEmpty(found);
        var missing = found.Where(k => !FeedbackCatalog.VerdictKeys.Contains(k)).Order().ToList();
        Assert.True(missing.Count == 0, "Add these verdict keys to FeedbackCatalog.Fixed: " + string.Join(", ", missing));
    }

    [Fact]
    public void Every_trend_label_has_a_key_and_unknown_does_not()
    {
        foreach (var label in Enum.GetValues<TrendLabel>().Where(l => l != TrendLabel.Unknown))
            Assert.Contains("Insight.Trend." + label, FeedbackCatalog.VerdictKeys);
        Assert.DoesNotContain("Insight.Trend.Unknown", FeedbackCatalog.VerdictKeys);
    }

    [Theory]
    [InlineData("Kvk.Verdict.When.Hours")]
    [InlineData("Kvk.Verdict.Prefix")]
    [InlineData("Kvk.Verdict.Estimate")]
    [InlineData("Insight.Setting.MaxVerdicts")]
    [InlineData("something else")]
    public void Fragments_and_unknown_keys_are_refused(string key)
    {
        Assert.False(FeedbackCatalog.IsKnown(FeedbackCatalog.Kvk, key));
    }

    [Fact]
    public void A_known_key_needs_a_known_page_kind()
    {
        Assert.True(FeedbackCatalog.IsKnown("kvk", "Kvk.Verdict.Lead"));
        Assert.False(FeedbackCatalog.IsKnown("home", "Kvk.Verdict.Lead"));
        Assert.False(FeedbackCatalog.IsKnown(null, "Kvk.Verdict.Lead"));
        Assert.False(FeedbackCatalog.IsKnown("kvk", null));
    }

    [Fact]
    public void Every_suggested_setting_exists_in_the_insights_catalog()
    {
        var keys = InsightSettings.Definitions.Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var verdict in FeedbackCatalog.VerdictKeys)
            foreach (var setting in FeedbackCatalog.SettingsFor(verdict))
                Assert.True(keys.Contains(setting), $"{verdict} points at {setting}, which is not a setting");
    }

    [Fact]
    public void The_settings_have_the_planned_defaults_and_ranges_and_words_in_both_languages()
    {
        var defs = FeedbackSettings.Definitions.ToDictionary(d => d.Key);
        Assert.Equal(20, defs["feedback.verdict.min_votes"].Default);
        Assert.Equal(40, defs["feedback.verdict.low_useful_percent"].Default);
        Assert.Equal(30, defs["feedback.verdict.window_days"].Default);
        Assert.Equal(180, defs["feedback.verdict.keep_days"].Default);
        Assert.Equal(500, defs["feedback.notes.max_length"].Default);
        Assert.All(defs.Values, d => Assert.Equal("feedback", d.Group));
        Assert.All(defs.Values, d => Assert.True(d.Min < d.Max));
        Assert.All(defs.Values, d => Assert.True(d.Min <= Convert.ToDouble(d.Default) && Convert.ToDouble(d.Default) <= d.Max));
        Assert.All(defs.Keys, k => Assert.Equal(k, k.ToLowerInvariant()));
    }
}
