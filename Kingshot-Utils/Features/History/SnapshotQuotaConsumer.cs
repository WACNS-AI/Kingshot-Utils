using System.Globalization;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Features.History;

/// <summary>
/// The daily history snapshot: one alliance read per tracked alliance, then the tracked players in batches of 50. A batch is billed per id or per
/// call by <c>quota.cost.players</c> (until measured, per id is the safe assumption). Departed members are not counted (a handful); the observed
/// column shows the real figure.
/// </summary>
public sealed class SnapshotQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "snapshot.job";
    public string LabelKey => "Quota.Consumer.Snapshot";
    public string EnabledSettingKey => "site.SnapshotJobEnabled";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.SnapshotJob];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var f = ctx.Facts;
        var players = f.WatchedPlayers + (ctx.Site.SnapshotLinkedPlayers ? f.LinkedPlayers : 0) + f.DepartedTracked;
        var requests = (int)Math.Ceiling(players / (double)PlayerBatch.MaxIds);
        var perRequest = requests == 0 ? 1 : players / (double)requests;
        return
        [
            new QuotaLine("GET /alliances/{kid}/{tag}", "", "Admin.Quota.Freq.OnceADay", f.WatchedAlliances, CostClass.Charged, 1, false, "alliance"),
            new QuotaLine(
                "GET /players?ids=",
                $"ids={PlayerBatch.MaxIds.ToString(CultureInfo.InvariantCulture)} a call",
                "Admin.Quota.Freq.OnceADay",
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
