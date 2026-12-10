using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;

namespace Kingshot_Utils.Features.Home;

/// <summary>
/// Home itself (<c>home.page</c>, S9 section 7): every view reads stored copies and the database only, so it makes no game call and costs nothing.
/// The line is listed (zero calls, free) so the quota table shows that Home was counted and what it relies on.
/// </summary>
public sealed class HomePageQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "home.page";
    public string LabelKey => "Quota.Consumer.HomePage";
    public string EnabledSettingKey => "";
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.Visitor];
    public bool Informational => true;

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx) =>
        [new QuotaLine("(stored copies)", "", "Quota.Home.Freq.Stored", 0, CostClass.Free, 1, false, "player")];
}

/// <summary>
/// First run's player link (<c>home.first-run-link</c>, S9 section 7): <c>GET /players/{id}</c> (base include, interactive lane) when a typed ID has no
/// stored copy; Account's "link my player" runs through the same flow. About one read per new linking user: the owner's estimate of new links a day
/// (<c>home.first_run.expected_links_per_day</c>, 15 at about 300 daily users) stands until the observed figure replaces it. These calls run as a visitor's
/// own press, so they are part of the visitors' lane and shown here for information.
/// </summary>
public sealed class HomeFirstRunLinkQuotaConsumer : IQuotaConsumer
{
    public string FeatureKey => "home.first-run-link";
    public string LabelKey => "Quota.Consumer.HomeFirstRunLink";
    public string EnabledSettingKey => HomeSettings.FirstRunEnabled.Key;
    public IReadOnlyList<string> SourceTags { get; } = [ApiCallSource.Visitor];
    public bool Informational => true;

    public IReadOnlyList<QuotaLine> Estimate(QuotaContext ctx) =>
        [
            new QuotaLine(
                "GET /players/{id}",
                "include=base",
                "Quota.Home.Freq.FirstRun",
                ctx.Settings.Get(HomeSettings.FirstRunExpectedLinksPerDay),
                CostClass.Charged,
                1,
                false,
                "player",
                ApiOnly: true
            ),
        ];
}
