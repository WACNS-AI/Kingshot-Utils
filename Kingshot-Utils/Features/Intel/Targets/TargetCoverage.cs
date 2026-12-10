using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// Which user targets the daily job refreshes: the same <see cref="TargetSelection"/> the snapshot job uses, kept in memory for
/// <c>targets.coverage_cache_seconds</c> so the list can mark the ones beyond the cap "Not refreshed daily" without a query on every page view.
/// </summary>
public sealed class TargetCoverage(TargetStore store, ISettings settings, TimeProvider time)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (DateTimeOffset At, IReadOnlySet<string> Keys)? _cache;

    /// <summary>The keys, as <c>kind:key</c>, of the entities the job refreshes today.</summary>
    public async Task<IReadOnlySet<string>> RefreshedAsync(CancellationToken ct)
    {
        var lifetime = TimeSpan.FromSeconds(await settings.GetAsync(TargetSettings.CoverageCacheSeconds, ct));
        if (_cache is { } fresh && time.GetUtcNow() - fresh.At < lifetime)
            return fresh.Keys;
        await _gate.WaitAsync(ct);
        try
        {
            if (_cache is { } again && time.GetUtcNow() - again.At < lifetime)
                return again.Keys;
            var keys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (kind, cap) in new[]
                {
                    (TargetKind.Player, await settings.GetAsync(TargetSettings.TrackedPlayersCap, ct)),
                    (TargetKind.Alliance, await settings.GetAsync(TargetSettings.TrackedAlliancesCap, ct)),
                    (TargetKind.Kingdom, await settings.GetAsync(TargetSettings.TrackedKingdomsCap, ct)),
                })
            {
                foreach (var e in TargetSelection.Pick(await store.TrackedAsync(kind, ct), cap))
                    keys.Add(Id(kind, e.Key));
            }

            _cache = (time.GetUtcNow(), keys);
            return keys;
        }
        finally
        {
            _gate.Release();
        }
    }

    public static string Id(TargetKind kind, string key) => TargetKeys.ToDb(kind) + ":" + key;
}
