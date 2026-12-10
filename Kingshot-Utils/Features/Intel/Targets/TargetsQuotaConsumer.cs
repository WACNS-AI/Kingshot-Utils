using System.Globalization;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// What members' targets add to the daily job (spec S4 §7, <c>intel.targets-refresh</c>): one alliance read per tracked alliance, one kingdom read per
/// tracked kingdom, and the tracked players in batches of 50, each kind cut at its cap (<c>targets.tracked_*_cap</c>) so the worst case is bounded and
/// visible. Counts only what members track; the owner's Featured entries are counted by the snapshot job's own line. The calls run under the
/// snapshot job's source tag, so they share its background budget.
/// </summary>
public sealed class TargetsQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "intel.targets-refresh";
    public string LabelKey => "Quota.Consumer.Targets";
    public string EnabledSettingKey => "site.SnapshotJobEnabled";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.SnapshotJob];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var f = ctx.Facts;
        var players = Math.Min(f.TargetPlayers, ctx.Settings.Get(TargetSettings.TrackedPlayersCap));
        var alliances = Math.Min(f.TargetAlliances, ctx.Settings.Get(TargetSettings.TrackedAlliancesCap));
        var kingdoms = Math.Min(f.TargetKingdoms, ctx.Settings.Get(TargetSettings.TrackedKingdomsCap));
        // The kingdom step also reads the home kingdom and its KvK opponent once a day, whether or not a member tracks them (counted as two: the worst case).
        var homeKingdom = ctx.Site.HomeKingdomId is not null ? 2 : 0;
        var requests = (int)Math.Ceiling(players / (double)PlayerBatch.MaxIds);
        var perRequest = requests == 0 ? 1 : players / (double)requests;
        return
        [
            new QuotaLine("GET /alliances/{kid}/{tag}", "", "Quota.Targets.Freq.Daily", alliances, CostClass.Charged, 1, false, "alliance"),
            new QuotaLine("GET /kingdoms/{kid}", "include=boards", "Quota.Targets.Freq.Daily", kingdoms + homeKingdom, CostClass.Charged, 1, false, "kingdom"),
            new QuotaLine(
                "GET /players?ids=",
                $"ids={PlayerBatch.MaxIds.ToString(CultureInfo.InvariantCulture)} a call",
                "Quota.Targets.Freq.Daily",
                requests,
                CostClass.Charged,
                1,
                false,
                "players",
                UnitsPerCall: perRequest
            ),
        ];
    }
}
