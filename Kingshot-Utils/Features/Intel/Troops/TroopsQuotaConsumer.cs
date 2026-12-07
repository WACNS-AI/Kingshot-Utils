using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Intel.Troops;

/// <summary>
/// The troop tiers (spec S4 §7, <c>intel.troops</c>): <c>include=troops</c> rides on the player reads other features already make (visitors, crawler,
/// snapshot job), so it adds no request of its own. Shown as an informational line of zero calls. If the measurement the first live run records
/// (one read with and one without the include) shows a surcharge, the line becomes <c>players read per day x surcharge</c>; until then it is 0.
/// Off (the default) while <c>api.include_troops</c> is off.
/// </summary>
public sealed class TroopsQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "intel.troops";
    public string LabelKey => "Quota.Consumer.Troops";
    public string EnabledSettingKey => TroopSettings.IncludeTroops.Key;
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.Visitor, ApiCallSource.SnapshotJob];
    public bool Informational => true;

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx) =>
        [new QuotaLine("GET /players/{id}", "include=troops", "Quota.Troops.Freq.RidesOnReads", 0, CostClass.Free, 1, false, "player")];
}
