using System.Globalization;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>The gift-code roster sync: one alliance read per chosen alliance every <c>GiftRedeemSyncHours</c> (none while the sync is paused).</summary>
public sealed class RosterSyncQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "roster.sync";
    public string LabelKey => "Quota.Consumer.RosterSync";
    public string EnabledSettingKey => "";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.RosterSync];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var s = ctx.Site;
        var hours = Math.Clamp(s.GiftRedeemSyncHours, 1, 720);
        var alliances = s.RosterSyncPaused ? 0 : s.GiftRedeemSyncAlliances.Count;
        return
        [
            new QuotaLine(
                "GET /alliances/{kid}/{tag}",
                "include=info,roster",
                "Admin.Quota.Freq.EveryHours",
                alliances * 24.0 / hours,
                CostClass.Charged,
                1,
                false,
                "alliance",
                FrequencyArgs: [hours.ToString(CultureInfo.InvariantCulture)]
            ),
        ];
    }
}
