using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Me;

namespace Kingshot_Utils.Features.Home;

/// <summary>What "My player" needs from the settings and the gates, so the builder stays pure.</summary>
/// <param name="MaxVerdicts">The lesser of <c>home.me.max_verdicts</c> and <c>insights.max_verdicts</c>, or 0 when verdicts are hidden.</param>
/// <param name="ShowRing"><c>home.me.show_ring</c> and the percentile gate.</param>
/// <param name="PercentileTopCutoff"><c>insights.percentile_top_cutoff</c>.</param>
/// <param name="Percentiles">The <c>insights.percentiles</c> gate: off drops the percentile sentence too, not only the ring.</param>
/// <param name="Projections">The <c>insights.projections</c> gate.</param>
/// <param name="Anomalies">The <c>insights.anomalies</c> gate.</param>
public sealed record MyPlayerOptions(
    int MaxVerdicts,
    bool ShowRing,
    int PercentileTopCutoff,
    bool Percentiles = true,
    bool Projections = true,
    bool Anomalies = true
);

/// <summary>Turns the linked player (stored copy through <see cref="MeContext"/>) and the insight engine's answer into the card (S9 section 6.4). No I/O.</summary>
public static class MyPlayerBuilder
{
    public static MyPlayerVm Build(MeContext me, PlayerInsight? insight, MyPlayerOptions o, AdvisorStepVm? advisor)
    {
        var g = me.Governor ?? throw new ArgumentException("A linked player is required.", nameof(me));
        var name = g.OptedOut ? null : g.Nickname ?? me.DisplayName;
        var stale = me.DataStale;
        var vm = new MyPlayerVm(
            g.GovernorId,
            name,
            g.OptedOut ? null : g.AvatarUrl,
            g.OptedOut ? null : g.Kid,
            g.OptedOut ? null : me.Alliance?.Tag,
            RoleRank(me),
            g.OptedOut,
            NotRead: !g.OptedOut && g.Nickname is null && g.DataTime is null,
            stale,
            g.DataTime
        );
        if (g.OptedOut || vm.NotRead)
            return vm;

        var power = insight?.Series.FirstOrDefault(s => s.Metric == InsightEngine.Power);
        var latest = power?.Latest ?? g.Power;
        var result = new MyPlayerVm(
            vm.GovernorId,
            vm.Name,
            vm.AvatarUrl,
            vm.Kid,
            vm.AllianceTag,
            vm.RoleRank,
            false,
            false,
            stale,
            g.DataTime
        )
        {
            Power = latest,
            Power7dPct = Pct(power?.Delta7, latest),
            Pct30 = Pct(power?.Delta30, latest),
            Rel30 = power?.Rel30?.Label,
            Spark = power?.Spark.Where(p => p.Value is not null).Select(p => (double)p.Value!.Value).ToList() ?? [],
            AllianceRank = insight?.AllianceRank?.Rank,
            AllianceCount = insight?.AllianceRank?.Count,
            Advisor = advisor,
            Thin = insight?.Status == InsightStatus.Thin,
            StoredDays = insight?.Coverage.Points ?? 0,
        };

        if (insight is null || insight.Status is InsightStatus.NoData or InsightStatus.Removed)
            return result;

        return result with
        {
            Verdicts = o.MaxVerdicts > 0 ? Gated(insight.Verdicts, o.Percentiles, o.Projections, o.Anomalies).Take(o.MaxVerdicts).ToList() : [],
            Ring = o.ShowRing ? RingOf(insight.Percentile, o.PercentileTopCutoff) : null,
            OutsideTop100 = o.ShowRing && insight.Percentile is { OutsideTop100: true },
        };
    }

    /// <summary>
    /// Drops the verdicts whose own insight gate is closed to this visitor (a percentile, projection or anomaly sentence), before any count limit,
    /// so restricted content never comes back as prose.
    /// </summary>
    public static IEnumerable<Verdict> Gated(IEnumerable<Verdict> verdicts, bool percentiles, bool projections, bool anomalies) =>
        verdicts.Where(v =>
            v.Id switch
            {
                "percentile" => percentiles,
                "projection" => projections,
                "anomaly" => anomalies,
                _ => true,
            }
        );

    /// <summary>Delta over the value it grew from (<c>Delta / (Latest - Delta)</c>), as a percent; null when either is unknown or the base is not above zero.</summary>
    public static double? Pct(long? delta, long? latest)
    {
        if (delta is not { } d || latest is not { } l || l - d <= 0)
            return null;
        return d * 100.0 / (l - d);
    }

    /// <summary>
    /// The ring from S2's percentile: a top-8% player fills 92% and reads "8%" with "top in K241"; below the cutoff it reads "above" with the percentile itself.
    /// No ring without a percentile (and none when the board basis puts the player outside the top 100).
    /// </summary>
    public static MyRingVm? RingOf(PercentileInsight? p, int topCutoff)
    {
        if (p is not { Pct: { } pct })
            return null;
        var fill = Math.Clamp(pct, 0, 100);
        var top = Math.Max(1, (int)Math.Ceiling(100 - pct));
        var showTop = p.ShowTop || top <= topCutoff;
        return showTop
            ? new MyRingVm(fill, top.ToString(System.Globalization.CultureInfo.InvariantCulture) + "%", "top", true, top, p.Kid)
            : new MyRingVm(
                fill,
                ((int)Math.Floor(pct)).ToString(System.Globalization.CultureInfo.InvariantCulture) + "%",
                "above",
                false,
                (int)Math.Floor(pct),
                p.Kid
            );
    }

    private static int RoleRank(MeContext me) => me.Role == AllianceRole.Unknown ? 0 : (int)me.Role;
}
