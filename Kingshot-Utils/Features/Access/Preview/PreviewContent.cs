using System.Globalization;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.Features.ShareCards;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Access.Preview;

/// <summary>
/// What a signed-out visitor sees on a previewable page: a header, a few verdict lines, the share card and one sign-in panel.
/// Built by the page's own controller from stored data only; it never carries a roster, a coordinate, a shield or a burn.
/// </summary>
/// <param name="VerdictLines">From the insight engine (<see cref="PreviewBuilder.VerdictsAsync"/>), at most <c>preview.max_verdicts</c>.</param>
/// <param name="PanelTextKey">Resource key of the line above the sign-in button, for example <c>Preview.Panel.Roster</c>.</param>
/// <param name="NotStored">The subject is not in the stored data: the page says so and offers sign-in, and nothing was fetched.</param>
public sealed record PreviewContent(
    string Title,
    string? Subtitle,
    string? ShareCardUrl,
    IReadOnlyList<string> VerdictLines,
    string PanelTextKey,
    bool NotStored,
    string? AvatarUrl = null
);

/// <summary>Set by <see cref="RequireFeatureFilter"/> when an anonymous visitor gets the preview of a <see cref="PreviewableAttribute"/> action.</summary>
public static class PreviewMode
{
    public const string Key = "Kingshot.Preview";

    /// <summary>True while this request is a preview. Reads the feature key the filter stored.</summary>
    public static bool IsOn(HttpContext context) => context.Items.TryGetValue(Key, out var v) && v is string { Length: > 0 };

    internal static void Turn(HttpContext context, string featureKey) => context.Items[Key] = featureKey;
}

/// <summary>Catalog settings of the preview (group <c>limits</c>, next to <c>preview.per_ip_per_minute</c>).</summary>
public static class PreviewSettings
{
    public const string Group = "limits";

    public static readonly SettingKey<int> MaxVerdicts = new("preview.max_verdicts");
    public static readonly SettingKey<bool> Indexable = new("preview.indexable");

    [SettingDefinitions]
    public static IEnumerable<SettingDef> Definitions { get; } =
    [
        new(
            MaxVerdicts.Key,
            SettingType.Int,
            3,
            Group,
            "Setting.preview.max_verdicts.Label",
            "Setting.preview.max_verdicts.Help",
            Min: 0,
            Max: 5
        ),
        new(Indexable.Key, SettingType.Bool, false, Group, "Setting.preview.indexable.Label", "Setting.preview.indexable.Help"),
    ];
}

/// <summary>
/// Builds the <see cref="PreviewContent"/> of each previewable page, with the owner's verdict limit applied. It reads only fields of
/// the stored header (name, tag, kingdom, power, town center, member count), never a roster, a coordinate, a shield or a burn.
/// </summary>
public sealed class PreviewBuilder(ISettings settings, IStringLocalizer<SharedResource> l)
{
    public const string RosterPanel = "Preview.Panel.Roster";
    public const string PlayerPanel = "Preview.Panel.Player";

    public PreviewContent Build(
        string title,
        string? subtitle,
        string? shareCardUrl,
        string panelTextKey,
        IEnumerable<string>? verdicts = null,
        string? avatarUrl = null
    )
    {
        var max = Math.Clamp(settings.Current(PreviewSettings.MaxVerdicts), 0, 5);
        var lines = (verdicts ?? []).Where(v => !string.IsNullOrWhiteSpace(v)).Take(max).ToList();
        return new PreviewContent(title, subtitle, shareCardUrl, lines, panelTextKey, false, avatarUrl);
    }

    public PreviewContent NotStored(string title, string panelTextKey) => new(title, null, null, [], panelTextKey, true);

    /// <summary>
    /// The preview's verdict lines: the engine's lines in priority order (the best first), each one only when the visitor may see
    /// its kind (<c>insights.verdicts</c>, <c>insights.percentiles</c>, <c>insights.projections</c>, <c>insights.anomalies</c>), never
    /// a line that carries a name (a member of an alliance would show the roster), never the "not enough history yet" line (it says
    /// nothing to someone opening a shared link), never a line with a value missing, and at most <c>preview.max_verdicts</c>.
    /// Reads stored data only: the engine makes no MightPulse call.
    /// </summary>
    public async Task<IReadOnlyList<string>> VerdictsAsync(IEnumerable<Verdict> verdicts, IAccessService access, CancellationToken ct)
    {
        var max = Math.Clamp(settings.Current(PreviewSettings.MaxVerdicts), 0, 5);
        var lines = new List<string>();
        foreach (var verdict in verdicts)
        {
            if (lines.Count >= max)
                break;
            if (CarriesName(verdict) || verdict.TextKey == NoHistoryKey)
                continue;
            if (!await access.CanOpenAsync(FeatureKeyFor(verdict), ct))
                continue;
            if (Render(verdict) is { } line)
                lines.Add(line);
        }
        return lines;
    }

    /// <summary>
    /// The player page's lines for <see cref="VerdictsAsync"/>. A player's projection names the player they are about to pass
    /// (the engine puts that player's name in <c>tag</c>), so it is left out like every other line that names a person.
    /// </summary>
    public static IEnumerable<Verdict> PlayerLines(PlayerInsight insight) =>
        insight.Verdicts.Where(v => !(v.Id == "projection" && insight.Projection is { TargetTag.Length: 0 }));

    private const string NoHistoryKey = "Insight.Trend.Unknown";

    /// <summary>The sentence in the visitor's language, or null when the template or a value it needs is missing.</summary>
    private string? Render(Verdict verdict)
    {
        var template = l[verdict.TextKey];
        if (template.ResourceNotFound)
            return null;
        var args = verdict.Args;
        // The metric is a code ("power"); the sentence needs its name in the visitor's language.
        if (args.TryGetValue("metric", out var metric) && metric is string code)
        {
            var name = l["Insight.Metric." + code];
            if (name.ResourceNotFound)
                return null;
            args = new Dictionary<string, object?>(args) { ["metric"] = name.Value };
        }
        return VerdictText.TryRender(template.Value, args, CultureInfo.CurrentCulture, out var text) ? text : null;
    }

    /// <summary>True for a line that names a person: the neighbours line carries <c>a</c> and <c>b</c>, the alliance lines carry <c>name</c>.</summary>
    public static bool CarriesName(Verdict verdict) =>
        verdict.Id == "neighbours" || verdict.Args.ContainsKey("name") || verdict.Args.ContainsKey("a") || verdict.Args.ContainsKey("b");

    /// <summary>The feature key whose audience decides whether a verdict may appear in a preview (S2 §8.2, S4 §4.5).</summary>
    public static string FeatureKeyFor(Verdict verdict) =>
        verdict.Id switch
        {
            "percentile" => "insights.percentiles",
            "anomaly" => "insights.anomalies",
            "projection" => "insights.projections",
            _ => "insights.verdicts",
        };

    public PreviewContent Player(PlayerProfileVm p, IReadOnlyList<string>? verdicts = null)
    {
        var facts = new List<string?>
        {
            p.Alliance is { } a ? $"[{a.Tag}]" : null,
            p.Kid is { } kid ? l["Players.KingdomLink", kid.ToString(CultureInfo.CurrentCulture)].Value : null,
            p.Power is { } power ? l["Preview.Power", power.ToString("N0", CultureInfo.CurrentCulture)].Value : null,
            p.TownCenterLevel is { } tc ? l["Preview.TownCenter", tc.ToString(CultureInfo.CurrentCulture)].Value : null,
        };
        return Build(
            p.NickName is { Length: > 0 } nick ? nick : GovernorTitle(p.GovernorId),
            Join(facts),
            ShareCardUrls.Player(p.GovernorId),
            PlayerPanel,
            verdicts,
            avatarUrl: p.AvatarUrl
        );
    }

    public PreviewContent PlayerNotStored(string governorId) => NotStored(GovernorTitle(governorId), PlayerPanel);

    public PreviewContent Alliance(AllianceDetailsVm a, IReadOnlyList<string>? verdicts = null)
    {
        var facts = new List<string?>
        {
            $"[{a.Tag}]",
            l["Players.KingdomLink", a.Kid.ToString(CultureInfo.CurrentCulture)].Value,
            a.Power is { } power ? l["Preview.Power", power.ToString("N0", CultureInfo.CurrentCulture)].Value : null,
            a.MemberCount is { } members ? l["Preview.Members", members.ToString(CultureInfo.CurrentCulture)].Value : null,
        };
        return Build(
            a.Name is { Length: > 0 } name ? name : $"[{a.Tag}]",
            Join(facts),
            ShareCardUrls.Alliance(a.Kid, a.Tag),
            RosterPanel,
            verdicts,
            avatarUrl: a.FlagUrl
        );
    }

    public PreviewContent AllianceNotStored(int kid, string tag) =>
        NotStored($"[{tag}] {l["Players.KingdomLink", kid.ToString(CultureInfo.CurrentCulture)].Value}", RosterPanel);

    public PreviewContent KvkMatchups() => Build(l["Kvk.MatchupsTitle"].Value, null, null, RosterPanel);

    private string GovernorTitle(string governorId) => l["Players.Governor", governorId].Value;

    private static string? Join(IEnumerable<string?> parts)
    {
        var text = string.Join(" · ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return text.Length == 0 ? null : text;
    }
}
