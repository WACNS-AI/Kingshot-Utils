using System.Reflection;
using System.Xml.Linq;
using Kingshot_Utils.Features.Quota;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Quota;

/// <summary>
/// The rules of §6.3 in a form that fails the build: every kind of call has a cost setting and a line in some consumer, every source tag is
/// owned by a consumer, and a job's tag is in the background list unless its consumer has a budget of its own.
/// </summary>
public class QuotaArchitectureTests
{
    // Interactive sources: a person's own press (visitor, refresh button, admin, a rename check, a "Load it now" press, a transfers page load) is not background work.
    private static readonly string[] Exempt = [ApiCallSource.Visitor, ApiCallSource.RefreshButton, ApiCallSource.Admin, ApiCallSource.Verify, ApiCallSource.ScheduleFetch, ApiCallSource.TransfersPage];

    private static IReadOnlyList<IQuotaConsumer> Consumers() =>
        QuotaServiceCollectionExtensions.ConsumerTypes().Select(t => (IQuotaConsumer)Activator.CreateInstance(t)!).ToList();

    private static object Arg(Type t) =>
        t == typeof(int) ? 0
        : t == typeof(string) ? ""
        : t == typeof(IReadOnlyList<string>) ? Array.Empty<string>()
        : t.IsValueType ? Activator.CreateInstance(t)!
        : throw new NotSupportedException(t.Name);

    private static IEnumerable<string> ResourceKinds() =>
        typeof(MightPulseResource)
            .Assembly.GetTypes()
            .Where(t => t is { IsAbstract: false } && t.IsSubclassOf(typeof(MightPulseResource)))
            .Select(t => t.GetConstructors().Single())
            .Select(c => ((MightPulseResource)c.Invoke(c.GetParameters().Select(p => Arg(p.ParameterType)).ToArray())).Kind);

    private static QuotaContext Context(QuotaScenario s) =>
        new(new SiteSettings { HomeKingdomId = 1, HomeAllianceTag = "ABC", CrawlerEnabled = true }, new SettingsView(new Dictionary<string, object>()), QuotaFacts.Empty, s);

    [Fact]
    public void Every_kind_of_resource_has_a_cost_setting_and_a_consumer_line()
    {
        var kinds = ResourceKinds().Distinct().ToList();
        Assert.True(kinds.Count >= 11, "the resource kinds were not found");
        var lines = Consumers().SelectMany(c => c.Estimate(Context(QuotaScenario.NormalDay)).Concat(c.Estimate(Context(QuotaScenario.KvkPrepDay)))).Select(l => l.CostKind).ToHashSet();
        foreach (var kind in kinds)
        {
            Assert.NotNull(SettingsCatalog.TryFind("quota.cost." + kind));
            Assert.Contains(kind, lines);
            Assert.True(QuotaKinds.IsKnown(kind), $"{kind} is missing from QuotaKinds");
        }
    }

    [Fact]
    public void Every_line_names_a_known_kind()
    {
        foreach (var c in Consumers())
            foreach (var line in c.Estimate(Context(QuotaScenario.NormalDay)))
                Assert.True(QuotaKinds.IsKnown(line.CostKind), $"{c.FeatureKey}: unknown kind {line.CostKind}");
    }

    [Fact]
    public void Every_source_tag_but_the_visitor_ones_belongs_to_a_consumer()
    {
        var owned = Consumers().SelectMany(c => c.SourceTags).ToHashSet();
        var tags = typeof(ApiCallSource)
            .GetFields(BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy)
            .Where(f => f is { IsLiteral: true } && f.FieldType == typeof(string))
            .Select(f => (string)f.GetRawConstantValue()!)
            .ToList();
        Assert.Contains(ApiCallSource.RosterSync, tags);
        foreach (var tag in tags.Except(Exempt))
            Assert.Contains(tag, owned);
    }

    [Fact]
    public void A_job_tag_is_in_the_background_list_unless_its_consumer_has_its_own_budget()
    {
        foreach (var c in Consumers().Where(c => !c.OwnBudget))
            foreach (var tag in c.SourceTags.Except(Exempt))
                Assert.Contains(tag, ApiCallSource.Background);
        foreach (var c in Consumers().Where(c => c.OwnBudget))
            foreach (var tag in c.SourceTags)
                Assert.DoesNotContain(tag, ApiCallSource.Background);
    }

    [Fact]
    public void Tags_fit_the_source_column_and_keys_fit_the_plan_table()
    {
        var consumers = Consumers();
        Assert.Equal(consumers.Count, consumers.Select(c => c.FeatureKey).Distinct().Count());
        foreach (var c in consumers)
        {
            Assert.InRange(c.FeatureKey.Length, 1, 60);
            Assert.All(c.SourceTags, t => Assert.InRange(t.Length, 1, 20));
        }
        foreach (var tag in ApiCallSource.Background)
            Assert.InRange(tag.Length, 1, 20);
    }

    [Fact]
    public void Every_consumer_has_english_and_arabic_text_and_a_switch_that_resolves()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Resources")))
            dir = dir.Parent;
        HashSet<string> Keys(string file) =>
            XDocument.Load(Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources", file)).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet(StringComparer.Ordinal);
        var en = Keys("SharedResource.resx");
        var ar = Keys("SharedResource.ar.resx");
        foreach (var c in Consumers())
        {
            Assert.Contains(c.LabelKey, en);
            Assert.Contains(c.LabelKey, ar);
            foreach (var line in new[] { QuotaScenario.NormalDay, QuotaScenario.KvkPrepDay }.SelectMany(s => c.Estimate(Context(s))))
            {
                Assert.Contains(line.Frequency, en);
                Assert.Contains(line.Frequency, ar);
            }

            var key = c.EnabledSettingKey;
            if (key.StartsWith("site.", StringComparison.Ordinal))
                Assert.Equal(typeof(bool), typeof(SiteSettings).GetProperty(key["site.".Length..])?.PropertyType);
            else if (key.Length > 0)
                Assert.Equal(SettingType.Bool, SettingsCatalog.Find(key).Type);
        }
    }

    [Fact]
    public void The_planner_reads_every_consumer_without_any_input()
    {
        var plan = QuotaCalculator.Build(Consumers(), new SiteSettings(), new SettingsView(new Dictionary<string, object>()), QuotaFacts.Empty);
        Assert.Equal(Consumers().Count, plan.Consumers.Count);
        Assert.Equal(QuotaVerdict.Unknown, plan.Normal.Verdict);
    }
}
