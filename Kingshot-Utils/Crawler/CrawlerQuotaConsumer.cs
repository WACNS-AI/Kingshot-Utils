using System.Globalization;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Crawler;

/// <summary>
/// The crawler runs under a budget of its own, not the shared background one. On auto-scale it takes whatever room the visitors' reserve leaves
/// (the planner clips it to the room the other lines leave); otherwise it spends up to <c>CrawlerMaxCallsPerDay</c>. The split by kind follows
/// what it did over the last days, or its settings until there is history. The budget is in requests as MightPulse bills them, so a kind
/// whose calls cost more gets fewer calls out of it.
/// </summary>
public sealed class CrawlerQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "crawler";
    public string LabelKey => "Quota.Consumer.Crawler";
    public string EnabledSettingKey => "site.CrawlerEnabled";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.Crawler];
    public bool OwnBudget => true;

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var s = ctx.Site;
        var f = ctx.Facts;
        var fills = s.CrawlerAutoScale && f.BackgroundDailyCapacity > 0;
        var total = fills ? f.BackgroundDailyCapacity : Math.Max(0, s.CrawlerMaxCallsPerDay);
        var burst = s.CrawlerAutoScale ? Math.Max(1, s.CrawlerParallelPerKey) * Math.Max(1, f.ActiveKeys) : Math.Max(1, s.CrawlerParallelism);
        var inv = CultureInfo.InvariantCulture;

        var weights = f.BySourceKind.Where(r => r.Source == ApiCallSource.Crawler && QuotaKinds.IsKnown(r.Kind)).Select(r => (r.Kind, W: r.AvgPerDay)).ToList();
        if (weights.Sum(w => w.W) <= 0)
            weights =
            [
                ("kingdoms", 1),
                ("kingdom", 1),
                ("ranks", 2),
                ("alliance", 3),
                ("alliancefull", s.CrawlerPlayerDetails && s.CrawlerAllianceMembersFull && ctx.Settings.Get(QuotaSettings.Cost("alliancefull")) == CostMode.PerCall ? 1 : 0),
                ("players", s.CrawlerPlayerDetails || s.CrawlerRefreshStored ? 3 : 0), // players always go out as lists
            ];
        static double UnitsOf(string kind) =>
            kind switch
            {
                "players" => CrawlerJob.PlayerBatchSize,
                "alliancefull" => RequestCosts.AssumedMembers,
                _ => 1,
            };
        var billed = weights.Sum(w => w.W * QuotaCalculator.CostFactor(w.Kind, UnitsOf(w.Kind), ctx.Settings, f).Factor);
        return weights
            .Where(w => w.W > 0)
            .Select(w =>
                new QuotaLine(
                    QuotaKinds.Endpoint(w.Kind),
                    "max_age, follow-up",
                    fills ? "Admin.Quota.Freq.CrawlerAuto" : "Admin.Quota.Freq.CrawlerCap",
                    total * (w.W / billed),
                    CostClass.Charged,
                    burst,
                    false,
                    w.Kind,
                    UnitsOf(w.Kind),
                    FillsRemaining: fills,
                    FrequencyArgs: [total.ToString(inv)]
                )
            )
            .ToList();
    }
}
