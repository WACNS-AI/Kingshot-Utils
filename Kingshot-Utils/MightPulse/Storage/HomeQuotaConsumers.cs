using Kingshot_Utils.Features.Quota;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>The home kingdom's kingdom, alliance, KvK and events reads, every <c>HomeDataRefreshMinutes</c> (see <see cref="HomeRefreshJob"/>).</summary>
public sealed class HomeRefreshQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "home.refresh";
    public string LabelKey => "Quota.Consumer.HomeRefresh";
    public string EnabledSettingKey => "";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.HomeJob];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var s = ctx.Site;
        if (s.HomeKingdomId is null)
            return [];
        var minutes = Math.Max(1, s.HomeDataRefreshMinutes);
        var perDay = 1440.0 / minutes;
        string[] args = [minutes.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        QuotaLine Line(string kind, string endpoint) => new(endpoint, "", "Admin.Quota.Freq.EveryMinutes", perDay, CostClass.Charged, 1, false, kind, FrequencyArgs: args);
        var lines = new List<QuotaLine> { Line("kingdom", "GET /kingdoms/{kid}") };
        if (!string.IsNullOrWhiteSpace(s.HomeAllianceTag))
            lines.Add(Line("alliance", "GET /alliances/{kid}/{tag}"));
        lines.Add(Line("kvk", "GET /kingdoms/{kid}/kvk"));
        lines.Add(Line("events", "GET /kingdoms/{kid}/events"));
        return lines;
    }
}

/// <summary>
/// The home KvK scores: every <c>HomeScoresRefreshMinutes</c> while a stored battle-day window (widened by <c>KvkGraceMinutes</c>) covers now,
/// every <c>HomeScoresIdleMinutes</c> otherwise. A KvK prep day is the peak the planner is built to show.
/// </summary>
public sealed class HomeKvkScoresQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "home.kvk-scores";
    public string LabelKey => "Quota.Consumer.HomeKvkScores";
    public string EnabledSettingKey => "";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.HomeJob];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var s = ctx.Site;
        if (s.HomeKingdomId is null)
            return [];
        var refresh = Math.Max(1, s.HomeScoresRefreshMinutes);
        var idle = s.HomeScoresIdleMinutes;
        double Idle(double minutes) => idle > 0 ? minutes / idle : 0;
        var perDay = ctx.Scenario == QuotaScenario.NormalDay
            ? Idle(1440)
            : RunningMinutes(ctx) / refresh + Idle(1440 - RunningMinutes(ctx));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        return
        [
            new QuotaLine(
                "GET /kingdoms/{kid}/kvk/scores",
                "",
                "Admin.Quota.Freq.KvkScores",
                perDay,
                CostClass.Charged,
                1,
                false,
                "kvkscores",
                FrequencyArgs: [refresh.ToString(inv), idle > 0 ? idle.ToString(inv) : "-"]
            ),
        ];
    }

    private static double RunningMinutes(QuotaContext ctx) =>
        Math.Min(1440, ctx.Facts.KvkPrepDayMinutes + Math.Max(0, ctx.Site.KvkGraceMinutes));
}

/// <summary>Refresh on view: a page opened with a stale copy queues a background refresh. Estimated from what it did over the last days, capped by the background budget.</summary>
public sealed class RefreshOnViewQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "refresh.on-view";
    public string LabelKey => "Quota.Consumer.RefreshOnView";
    public string EnabledSettingKey => "site.RefreshOnView";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.AutoRefresh];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var rows = ctx.Facts.BySourceKind.Where(r => r.Source == ApiCallSource.AutoRefresh).ToList();
        var cap = Math.Max(0, ctx.Site.BackgroundMaxCallsPerDay);
        var total = rows.Sum(r => r.AvgPerDay);
        var scale = total > cap && total > 0 ? cap / total : 1;
        string[] args = [cap.ToString(System.Globalization.CultureInfo.InvariantCulture)];
        if (rows.Count == 0)
            return [new QuotaLine(QuotaKinds.Endpoint("player"), "max_age", "Admin.Quota.Freq.OnView", 0, CostClass.Charged, 1, false, "player", FrequencyArgs: args, ApiOnly: true)];
        return rows
            .Select(r => new QuotaLine(QuotaKinds.Endpoint(r.Kind), "max_age", "Admin.Quota.Freq.OnView", r.AvgPerDay * scale, CostClass.Charged, 1, false, r.Kind, FrequencyArgs: args, ApiOnly: true))
            .ToList();
    }
}
