using Kingshot_Utils.MightPulse.Site;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>A website source that answers nothing, so integration tests exercise the API path unchanged.</summary>
public sealed class SkippingSiteSource : IMightPulseSiteSource
{
    public Task<SiteFetch<T>> TryGetAsync<T>(MightPulseResource resource, CancellationToken ct) =>
        Task.FromResult(new SiteFetch<T>(SiteOutcome.Skipped));
}

/// <summary>A website source with a scripted answer per resource key; records what it was asked.</summary>
public sealed class ScriptedSiteSource : IMightPulseSiteSource
{
    private readonly Dictionary<string, object> _answers = new(StringComparer.Ordinal);
    public List<string> Asked { get; } = [];

    public ScriptedSiteSource Answer<T>(MightPulseResource resource, SiteFetch<T> fetch)
    {
        _answers[resource.Key] = fetch;
        return this;
    }

    public Task<SiteFetch<T>> TryGetAsync<T>(MightPulseResource resource, CancellationToken ct)
    {
        Asked.Add(resource.Key);
        return Task.FromResult(
            _answers.TryGetValue(resource.Key, out var a) && a is SiteFetch<T> f ? f : new SiteFetch<T>(SiteOutcome.Skipped)
        );
    }
}
