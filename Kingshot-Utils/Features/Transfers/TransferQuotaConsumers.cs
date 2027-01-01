using System.Globalization;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Transfers;

/// <summary>
/// The transfers job: the list of transfers every <c>transfers.index_hours</c> and, while a transfer runs, every group every
/// <c>transfers.live_minutes</c>. The planner knows no transfer days, so both scenarios count a live one: never too low.
/// </summary>
public sealed class TransfersQuotaConsumer : IQuotaConsumer
{
    /// <summary>The number of groups assumed before the first read: the API's documentation does not say how many there are.</summary>
    public const int AssumedGroups = 10;

    public string FeatureKey => "transfers.feed";
    public string LabelKey => "Quota.Consumer.Transfers";
    public string EnabledSettingKey => TransferSettings.Enabled.Key;
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.Transfers];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var hours = Math.Max(1, ctx.Settings.Get(TransferSettings.IndexHours));
        var minutes = Math.Max(1, ctx.Settings.Get(TransferSettings.LiveMinutes));
        var groups = GroupsRead(ctx);
        var inv = CultureInfo.InvariantCulture;
        return
        [
            new QuotaLine(
                QuotaKinds.Endpoint("transfers"), "", "Admin.Quota.Freq.EveryHours", 24.0 / hours, CostClass.Charged, 1, false, "transfers",
                FrequencyArgs: [hours.ToString(inv)], ApiOnly: true
            ),
            // One run reads the groups back to back, so all of them can fall in the same minute.
            new QuotaLine(
                QuotaKinds.Endpoint("transfergroup"), "", "Quota.Transfers.Freq.LiveGroups", 1440.0 / minutes * groups, CostClass.Charged, groups, false,
                "transfergroup", FrequencyArgs: [minutes.ToString(inv), groups.ToString(inv)], ApiOnly: true
            ),
        ];
    }

    private static int GroupsRead(QuotaContext ctx)
    {
        var all = ctx.Facts.TransferGroups > 0 ? ctx.Facts.TransferGroups : AssumedGroups;
        return ctx.Settings.Get(TransferSettings.Groups) switch
        {
            TransferSettings.GroupsHome => 1,
            // The home kingdom's group, the opponent's and one per tracked kingdom. No tracked kingdom known: all of them.
            TransferSettings.GroupsTracked when ctx.Facts.TargetKingdoms > 0 => Math.Min(all, 2 + ctx.Facts.TargetKingdoms),
            _ => all,
        };
    }
}

/// <summary>
/// Page loads of a kingdom no stored group covers, counted at the whole site's daily cap (the highest they can be). Its own switch is
/// <c>transfers.page_load</c>; with the feed off there is no page to open, so the line is zero.
/// </summary>
public sealed class TransfersPageQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "transfers.page";
    public string LabelKey => "Quota.Consumer.TransfersPage";
    public string EnabledSettingKey => TransferSettings.PageLoad.Key;
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.TransfersPage];

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx)
    {
        var cap = Math.Max(0, ctx.Settings.Get(TransferSettings.PageLoadMaxPerDay));
        return
        [
            new QuotaLine(
                QuotaKinds.Endpoint("kingdomtransfers"), "", "Quota.Transfers.Freq.PageLoads",
                ctx.Settings.Get(TransferSettings.Enabled) ? cap : 0, CostClass.Charged, 1, false, "kingdomtransfers",
                FrequencyArgs: [cap.ToString(CultureInfo.InvariantCulture)], ApiOnly: true
            ),
        ];
    }
}
