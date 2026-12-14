using System.Globalization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// Which user targets the daily job refreshes: the same <see cref="TargetSelection"/> the snapshot job uses, kept in memory for
/// <c>targets.coverage_cache_seconds</c> so the list can mark the ones beyond the cap "Not refreshed daily" without a query on every page view.
/// </summary>
public sealed class TargetCoverage(
    TargetStore store,
    ISettings settings,
    TimeProvider time,
    ISiteSettingsService? siteSettings = null,
    History.WatchlistStore? watchlist = null,
    Accounts.GovernorLinkStore? links = null,
    IServiceScopeFactory? scopes = null
)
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
                foreach (var e in TargetSelection.Pick(await store.TrackedAsync(kind, ct), cap, time.GetUtcNow().UtcDateTime, await settings.GetAsync(TargetSettings.UnstoredGraceDays, ct)))
                    keys.Add(Id(kind, e.Key));
            }

            await AddAlwaysCoveredAsync(keys, ct);

            _cache = (time.GetUtcNow(), keys);
            return keys;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// What the job refreshes whatever the caps say: the home alliance, the watchlist (the owner's Featured entries), linked players, the home
    /// kingdom and its KvK opponent. Kept beside the job's own selection so the list never marks one of these "Not refreshed daily".
    /// </summary>
    private async Task AddAlwaysCoveredAsync(HashSet<string> keys, CancellationToken ct)
    {
        if (siteSettings is not null)
        {
            var site = await siteSettings.GetAsync(ct);
            if (site.HomeKingdomId is { } home)
            {
                keys.Add(Id(TargetKind.Kingdom, home.ToString(CultureInfo.InvariantCulture)));
                if (scopes is not null && await OpponentOfAsync(scopes, home, ct) is { } opponent)
                    keys.Add(Id(TargetKind.Kingdom, opponent.ToString(CultureInfo.InvariantCulture)));
                if (!string.IsNullOrWhiteSpace(site.HomeAllianceTag))
                    keys.Add(Id(TargetKind.Alliance, home.ToString(CultureInfo.InvariantCulture) + "/" + site.HomeAllianceTag));
            }

            if (site.SnapshotLinkedPlayers && links is not null)
            {
                foreach (var gid in await links.AllGovernorIdsAsync(ct))
                    keys.Add(Id(TargetKind.Player, gid));
            }
        }

        if (watchlist is null)
            return;
        foreach (var e in await watchlist.ListAsync(ct))
        {
            if (e.Kind == History.WatchKind.Player && e.GovernorId is { } g)
                keys.Add(Id(TargetKind.Player, g.ToString(CultureInfo.InvariantCulture)));
            else if (e.Kind == History.WatchKind.Alliance && e.Kid is { } k && !string.IsNullOrEmpty(e.Tag))
                keys.Add(Id(TargetKind.Alliance, k.ToString(CultureInfo.InvariantCulture) + "/" + e.Tag));
        }
    }

    private static async Task<int?> OpponentOfAsync(IServiceScopeFactory scopes, int kid, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var opponent = scope.ServiceProvider.GetService<Kvk.Dossier.IKvkOpponent>();
            return opponent is null ? null : (await opponent.ForAsync(kid, ct))?.OpponentKid;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

    public static string Id(TargetKind kind, string key) => TargetKeys.ToDb(kind) + ":" + key;
}
