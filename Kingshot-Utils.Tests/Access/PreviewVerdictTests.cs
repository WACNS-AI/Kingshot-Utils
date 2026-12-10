using System.Globalization;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Access.Preview;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Tests.Access;

/// <summary>The verdict lines a signed-out preview shows (S1 §4.3, S2 §6.2): order, cap, gates and the no-names rule. No host, no database.</summary>
public class PreviewVerdictTests
{
    private sealed class GatedAccess(params string[] closedKeys) : IAccessService
    {
        public Task<FeatureGate> GateAsync(string featureKey, CancellationToken ct = default) =>
            Task.FromResult<FeatureGate>(closedKeys.Contains(featureKey) ? new FeatureGate.NeedsSignIn() : new FeatureGate.Allowed());

        public Task<bool> CanAsync(string featureKey, CancellationToken ct = default) => Task.FromResult(!closedKeys.Contains(featureKey));
    }

    private sealed class FakeSettings(int maxVerdicts) : ISettings
    {
        public T Current<T>(SettingKey<T> key) =>
            (T)(object)(key.Key == PreviewSettings.MaxVerdicts.Key ? maxVerdicts : throw new KeyNotFoundException(key.Key));

        public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

        public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
    }

    /// <summary>Returns the template registered for each key, so the tests see the rendered sentence.</summary>
    private sealed class TemplateLocalizer(IReadOnlyDictionary<string, string> templates) : IStringLocalizer<SharedResource>
    {
        public LocalizedString this[string name] => new(name, templates.GetValueOrDefault(name, name), !templates.ContainsKey(name));

        public LocalizedString this[string name, params object[] arguments] => new(name, templates.GetValueOrDefault(name, name));

        public IEnumerable<LocalizedString> GetAllStrings(bool includeParentCultures) => [];
    }

    private static readonly Dictionary<string, string> Templates = new()
    {
        ["Insight.Trend.Growing"] = "Growing: +{pct}% a week",
        ["Insight.Rank.Alliance"] = "Rank {rank} of {count} in [{tag}]",
        ["Insight.Pct.Above"] = "Above {pct}% of kingdom {kid}",
        ["Insight.Alliance.Fastest"] = "{name} grew fastest",
        ["Insight.Share"] = "{pct}% of kingdom {kid}",
        ["Insight.Neighbours"] = "Close in power to {a} and {b}",
        ["Insight.Trend.Unknown"] = "Not enough history yet ({days} days stored)",
        ["Insight.Pct.Top"] = "Top {top}% of Kingdom {kid} by {metric}",
        ["Insight.Metric.power"] = "القوة",
        ["Insight.Project.Pass"] = "At this pace passes {tag} in about {days} days",
    };

    private static Verdict V(string id, string key, IReadOnlyDictionary<string, object?>? args = null) =>
        VerdictFactory.Create(id, VerdictSeverity.Neutral, key, args, 50);

    [Fact]
    public async Task Lines_follow_the_engine_order_and_stop_at_the_setting()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 2), new TemplateLocalizer(Templates));
        var verdicts = new[]
        {
            V("trend", "Insight.Trend.Growing", new Dictionary<string, object?> { ["pct"] = 1.6 }),
            V("rank", "Insight.Rank.Alliance", new Dictionary<string, object?> { ["rank"] = 3, ["count"] = 40, ["tag"] = "ABC" }),
            V("share", "Insight.Share", new Dictionary<string, object?> { ["pct"] = 4.25, ["kid"] = 1001 }),
        };

        var lines = await builder.VerdictsAsync(verdicts, new GatedAccess(), CancellationToken.None);

        Assert.Equal(["Growing: +1.6% a week", "Rank 3 of 40 in [ABC]"], lines);
    }

    [Fact]
    public async Task A_zero_setting_shows_no_lines()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 0), new TemplateLocalizer(Templates));
        var lines = await builder.VerdictsAsync([V("trend", "Insight.Trend.Growing", new Dictionary<string, object?> { ["pct"] = 1 })], new GatedAccess(), CancellationToken.None);

        Assert.Empty(lines);
    }

    [Fact]
    public async Task A_line_that_names_a_member_is_never_shown()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 3), new TemplateLocalizer(Templates));
        var verdicts = new[]
        {
            V("fastest", "Insight.Alliance.Fastest", new Dictionary<string, object?> { ["name"] = "Member", ["pct"] = 9 }),
            V("share", "Insight.Share", new Dictionary<string, object?> { ["pct"] = 4, ["kid"] = 1001 }),
        };

        var lines = await builder.VerdictsAsync(verdicts, new GatedAccess(), CancellationToken.None);

        Assert.Equal(["4% of kingdom 1001"], lines);
    }

    [Fact]
    public async Task The_neighbours_line_names_two_players_so_it_is_never_shown()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 3), new TemplateLocalizer(Templates));
        var verdicts = new[]
        {
            V("neighbours", "Insight.Neighbours", new Dictionary<string, object?> { ["a"] = "Ann", ["b"] = "Bob" }),
            V("share", "Insight.Share", new Dictionary<string, object?> { ["pct"] = 4, ["kid"] = 1001 }),
        };

        var lines = await builder.VerdictsAsync(verdicts, new GatedAccess(), CancellationToken.None);

        Assert.Equal(["4% of kingdom 1001"], lines);
    }

    [Fact]
    public async Task A_percentile_line_is_hidden_when_its_feature_key_is_closed_to_the_visitor()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 3), new TemplateLocalizer(Templates));
        var verdicts = new[]
        {
            V("percentile", "Insight.Pct.Above", new Dictionary<string, object?> { ["pct"] = 80, ["kid"] = 1001 }),
            V("trend", "Insight.Trend.Growing", new Dictionary<string, object?> { ["pct"] = 1 }),
        };

        var lines = await builder.VerdictsAsync(verdicts, new GatedAccess("insights.percentiles"), CancellationToken.None);

        Assert.Equal(["Growing: +1% a week"], lines);
    }

    [Theory]
    [InlineData("percentile", "insights.percentiles")]
    [InlineData("anomaly", "insights.anomalies")]
    [InlineData("projection", "insights.projections")]
    [InlineData("trend", "insights.verdicts")]
    [InlineData("share", "insights.verdicts")]
    public void Each_verdict_kind_is_gated_by_its_own_feature_key(string id, string expected) =>
        Assert.Equal(expected, PreviewBuilder.FeatureKeyFor(V(id, "Insight.Share")));

    [Fact]
    public void Render_fills_the_placeholders_in_the_given_culture()
    {
        var args = new Dictionary<string, object?> { ["pct"] = 1.5, ["kid"] = 1001, ["date"] = new DateOnly(2026, 12, 10) };

        var text = VerdictText.Render("{pct}% of kingdom {kid} on {date}", args, CultureInfo.InvariantCulture);

        Assert.Equal("1.5% of kingdom 1001 on 12/10/2026", text);
    }

    [Fact]
    public void Render_leaves_a_missing_value_empty()
    {
        var text = VerdictText.Render("Rank {rank} of {count}", new Dictionary<string, object?> { ["rank"] = null, ["count"] = 5 }, CultureInfo.InvariantCulture);

        Assert.Equal("Rank  of 5", text);
    }

    [Fact]
    public async Task The_not_enough_history_line_is_left_out_so_a_real_line_leads()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 1), new TemplateLocalizer(Templates));
        var verdicts = new[]
        {
            V("trend", "Insight.Trend.Unknown", new Dictionary<string, object?> { ["days"] = 2 }),
            V("share", "Insight.Share", new Dictionary<string, object?> { ["pct"] = 4, ["kid"] = 1001 }),
        };

        var lines = await builder.VerdictsAsync(verdicts, new GatedAccess(), CancellationToken.None);

        Assert.Equal(["4% of kingdom 1001"], lines);
    }

    [Fact]
    public async Task The_metric_code_is_shown_by_its_name_in_the_visitors_language()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 3), new TemplateLocalizer(Templates));
        var verdicts = new[] { V("percentile", "Insight.Pct.Top", new Dictionary<string, object?> { ["top"] = 5, ["kid"] = 1001, ["metric"] = "power" }) };

        var lines = await builder.VerdictsAsync(verdicts, new GatedAccess(), CancellationToken.None);

        Assert.Equal(["Top 5% of Kingdom 1001 by القوة"], lines);
    }

    [Fact]
    public async Task A_line_with_an_unknown_metric_a_missing_value_or_a_missing_template_is_left_out()
    {
        var builder = new PreviewBuilder(new FakeSettings(maxVerdicts: 3), new TemplateLocalizer(Templates));
        var verdicts = new[]
        {
            V("percentile", "Insight.Pct.Top", new Dictionary<string, object?> { ["top"] = 5, ["kid"] = 1001, ["metric"] = "gems" }),
            V("rank", "Insight.Rank.Alliance", new Dictionary<string, object?> { ["rank"] = null, ["count"] = 40, ["tag"] = "ABC" }),
            V("other", "Insight.NoSuchKey"),
            V("share", "Insight.Share", new Dictionary<string, object?> { ["pct"] = 4, ["kid"] = 1001 }),
        };

        var lines = await builder.VerdictsAsync(verdicts, new GatedAccess(), CancellationToken.None);

        Assert.Equal(["4% of kingdom 1001"], lines);
    }

    [Fact]
    public void A_players_projection_names_the_player_they_pass_so_it_is_left_out()
    {
        var projection = V("projection", "Insight.Project.Pass", new Dictionary<string, object?> { ["tag"] = "Ann", ["days"] = 5 });
        var share = V("share", "Insight.Share", new Dictionary<string, object?> { ["pct"] = 4, ["kid"] = 1001 });
        var insight = PlayerInsight.Empty(InsightStatus.Ok) with
        {
            Verdicts = [projection, share],
            Projection = new ProjectionInsight("", "Ann", 5, new DateOnly(2026, 12, 15)),
        };

        Assert.Equal([share], PreviewBuilder.PlayerLines(insight));
    }

    [Fact]
    public void TryRender_refuses_a_template_whose_value_is_missing()
    {
        Assert.False(VerdictText.TryRender("Rank {rank} of {count}", new Dictionary<string, object?> { ["count"] = 5 }, CultureInfo.InvariantCulture, out _));
        Assert.True(VerdictText.TryRender("Flat over {days} days", new Dictionary<string, object?> { ["days"] = 7, ["pct"] = null }, CultureInfo.InvariantCulture, out var text));
        Assert.Equal("Flat over 7 days", text);
    }
}
