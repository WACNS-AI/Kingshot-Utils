using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Transfers;

public class TransferQuotaTests
{
    private static IReadOnlyList<QuotaLine> Lines(
        IQuotaConsumer consumer,
        QuotaFacts? facts = null,
        QuotaScenario scenario = QuotaScenario.NormalDay,
        params (string Key, object Value)[] settings
    ) =>
        consumer.Estimate(new QuotaContext(new SiteSettings(), new SettingsView(settings.ToDictionary(s => s.Key, s => s.Value)), facts ?? QuotaFacts.Empty, scenario));

    private static double GroupCalls(QuotaFacts facts, params (string Key, object Value)[] settings) =>
        Lines(new TransfersQuotaConsumer(), facts, settings: settings).Single(l => l.CostKind == "transfergroup").CallsPerDay;

    [Fact]
    public void The_job_reads_the_list_and_every_group_of_a_live_transfer()
    {
        var job = new TransfersQuotaConsumer();
        Assert.Equal(("transfers.feed", "transfers.enabled"), (job.FeatureKey, job.EnabledSettingKey));
        Assert.Equal([ApiCallSource.Transfers], job.SourceTags);
        foreach (var scenario in new[] { QuotaScenario.NormalDay, QuotaScenario.KvkPrepDay })
            Assert.Equal(
                [("transfers", 4d), ("transfergroup", 240d)], // 10 groups assumed before the first read
                Lines(job, scenario: scenario).Select(l => (l.CostKind, l.CallsPerDay))
            );
    }

    [Fact]
    public void The_stored_number_of_groups_and_the_intervals_set_the_figure()
    {
        var facts = QuotaFacts.Empty with { TransferGroups = 12 };
        Assert.Equal(288, GroupCalls(facts));
        Assert.Equal(144, GroupCalls(facts, ("transfers.live_minutes", 120)));
        Assert.Equal(2, Lines(new TransfersQuotaConsumer(), facts, settings: ("transfers.index_hours", 12))[0].CallsPerDay);
    }

    [Theory]
    [InlineData("home", 12, 5, 24)]
    [InlineData("tracked", 12, 3, 120)] // the home kingdom, the opponent and three tracked kingdoms
    [InlineData("tracked", 12, 20, 288)] // never more than all groups
    [InlineData("tracked", 12, 0, 288)] // no tracked kingdoms known: all groups
    [InlineData("all", 12, 3, 288)]
    public void Fewer_groups_are_counted_when_fewer_are_read(string groups, int stored, int tracked, int calls) =>
        Assert.Equal(calls, GroupCalls(QuotaFacts.Empty with { TransferGroups = stored, TargetKingdoms = tracked }, ("transfers.groups", groups)));

    [Fact]
    public void Page_loads_count_at_their_daily_cap_while_the_feed_is_on()
    {
        var page = new TransfersPageQuotaConsumer();
        Assert.Equal(("transfers.page", "transfers.page_load"), (page.FeatureKey, page.EnabledSettingKey));
        Assert.Equal([ApiCallSource.TransfersPage], page.SourceTags);

        var line = Assert.Single(Lines(page, settings: ("transfers.enabled", true)));
        Assert.Equal(("kingdomtransfers", 100d), (line.CostKind, line.CallsPerDay));
        Assert.Equal(30, Lines(page, settings: [("transfers.enabled", true), ("transfers.page_load_max_per_day", 30)]).Single().CallsPerDay);
        Assert.Equal(0, Lines(page).Single().CallsPerDay); // transfers.enabled is off by default
    }

    [Fact]
    public void Nothing_is_planned_until_the_feed_is_switched_on()
    {
        IQuotaConsumer[] consumers = [new TransfersQuotaConsumer(), new TransfersPageQuotaConsumer()];
        double Planned(params (string Key, object Value)[] settings)
        {
            var plan = QuotaCalculator.Build(consumers, new SiteSettings(), new SettingsView(settings.ToDictionary(s => s.Key, s => s.Value)), QuotaFacts.Empty);
            return plan.Consumers.Where(c => c.Enabled).Sum(c => c.Normal.Charged);
        }

        Assert.Equal(0, Planned());
        Assert.Equal(344, Planned(("transfers.enabled", true)));
    }
}
