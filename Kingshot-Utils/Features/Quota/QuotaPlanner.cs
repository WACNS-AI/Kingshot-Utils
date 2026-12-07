using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Quota;

/// <summary>Builds the plan from the registered consumers, the stored settings and the facts. Makes no MightPulse call and saves nothing.</summary>
public sealed class QuotaPlanner(
    IEnumerable<IQuotaConsumer> consumers,
    QuotaFactsService facts,
    ISiteSettingsService site,
    ISettings settings
) : IQuotaPlanner
{
    public Task<QuotaPlan> BuildAsync(IReadOnlyDictionary<string, bool>? whatIf, CancellationToken ct) => BuildAsync(whatIf, null, ct);

    public async Task<QuotaPlan> BuildAsync(IReadOnlyDictionary<string, bool>? whatIf, QuotaPlanOverrides? pending, CancellationToken ct)
    {
        var s = pending?.Site ?? await site.GetAsync(ct).ConfigureAwait(false);
        var view = await SettingsView.LoadAsync(settings, pending?.Settings, ct).ConfigureAwait(false);
        var f = await facts.GetAsync(ct).ConfigureAwait(false);
        return QuotaCalculator.Build(consumers.ToList(), s, view, f, whatIf);
    }
}
