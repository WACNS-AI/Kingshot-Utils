using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Quota;

/// <summary>
/// What visitors cost: the observed calls of the visitor and refresh-button sources, by kind (every kind has a line, so the table shows what a
/// new kind would add to). Informational: the planner already counts the visitors' lane as the larger of these and <c>quota.visitor_floor</c>.
/// </summary>
public sealed class VisitorsQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "visitors.pages";
    public string LabelKey => "Quota.Consumer.Visitors";
    public string EnabledSettingKey => "";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.Visitor, ApiCallSource.RefreshButton];
    public bool Informational => true;

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx) =>
        QuotaKinds
            .All.Select(k =>
                new QuotaLine(
                    QuotaKinds.Endpoint(k.Kind),
                    "",
                    "Admin.Quota.Freq.Visitors",
                    ctx.Facts.AvgPerDay(SourceTags.ToList(), [k.Kind]),
                    CostClass.Charged,
                    1,
                    false,
                    k.Kind,
                    ApiOnly: true
                )
            )
            .ToList();
}
