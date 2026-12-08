using Kingshot_Utils.Features.Plans;
using System.Collections.Frozen;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Access;

/// <summary>An audience failed validation.</summary>
public sealed class FeatureAccessException(string code) : ArgumentException(code)
{
    public string Code { get; } = code;
}

/// <summary>Per-feature audience settings, cached in memory (single instance) and dropped on every save.</summary>
public sealed class FeatureAccessStore(IMySqlDb db, PlanService plans, TimeProvider time)
{
    /// <summary>After a failed load, reads rethrow the same failure for this long without asking the database again.</summary>
    public static readonly TimeSpan FailureLifetime = TimeSpan.FromSeconds(5);

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly FailureMemory _failures = new(time, FailureLifetime);
    private volatile IReadOnlyDictionary<string, string>? _cache;
    private int _version;

    public async Task<IReadOnlyDictionary<string, string>> GetAllAsync(CancellationToken ct = default)
    {
        if (_cache is { } cached)
        {
            return cached;
        }
        _failures.ThrowIfRecent();

        await _gate.WaitAsync(ct);
        try
        {
            if (_cache is { } again)
            {
                return again;
            }
            _failures.ThrowIfRecent();

            var version = Volatile.Read(ref _version);
            IReadOnlyList<Row> rows;
            try
            {
                rows = await db.QueryAsync<Row>("SELECT feature_key AS FeatureKey, audience AS Audience FROM feature_access", null, ct: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _failures.Remember(ex);
                throw;
            }

            _failures.Clear();
            var stored = rows.ToDictionary(r => r.FeatureKey, r => r.Audience, StringComparer.Ordinal);
            var all = FeatureCatalog
                .All.ToDictionary(f => f.Key, f => stored.GetValueOrDefault(f.Key) ?? f.Audience, StringComparer.Ordinal)
                .ToFrozenDictionary(StringComparer.Ordinal);
            // A save that ran while we were loading bumped the version; our rows may predate it, so do not cache them.
            if (version == Volatile.Read(ref _version))
            {
                _cache = all;
            }

            return all;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The audience for one feature from memory only. False when the cache is cold or the key is not in the catalog; never touches the database (the rate limiter's partition function calls it).</summary>
    public bool TryGetCached(string featureKey, out string audience)
    {
        if (_cache is { } cached && cached.TryGetValue(featureKey, out var found))
        {
            audience = found;
            return true;
        }
        audience = "";
        return false;
    }

    /// <summary>The audience as stored (or the catalog default) for one feature, or null for a key that is not in the catalog.</summary>
    public async Task<string?> GetAsync(string featureKey, CancellationToken ct = default) =>
        (await GetAllAsync(ct)).TryGetValue(featureKey, out var audience) ? audience : null;

    /// <summary>Saves the audience for a catalog feature. Throws <see cref="ArgumentException"/> for an unknown feature and <see cref="FeatureAccessException"/> for a bad audience.</summary>
    public async Task SaveAsync(string featureKey, string audience, CancellationToken ct = default)
    {
        if (FeatureCatalog.Find(featureKey) is not { } feature)
        {
            throw new ArgumentException("Unknown feature.", nameof(featureKey));
        }

        await ValidateAsync(feature, audience, ct);
        await db.ExecuteAsync(
            "INSERT INTO feature_access (feature_key, audience, updated_utc) VALUES (@featureKey, @audience, @now) "
                + "ON DUPLICATE KEY UPDATE audience = VALUES(audience), updated_utc = VALUES(updated_utc)",
            new
            {
                featureKey,
                audience,
                now = time.GetUtcNow().UtcDateTime,
            },
            ct
        );
        // Under the same lock as the loader's check-and-store, so a load that began before this save can never cache its older rows afterwards.
        await _gate.WaitAsync(CancellationToken.None);
        try
        {
            Interlocked.Increment(ref _version);
            _cache = null;
            _failures.Clear();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Saves one audience for several features (the bulk action). Every key is checked first, so a bad audience saves nothing.</summary>
    public async Task SaveManyAsync(IReadOnlyCollection<string> featureKeys, string audience, CancellationToken ct = default)
    {
        foreach (var key in featureKeys)
        {
            await ValidateAsync(FeatureCatalog.Find(key) ?? throw new ArgumentException("Unknown feature.", nameof(featureKeys)), audience, ct);
        }

        foreach (var key in featureKeys)
        {
            await SaveAsync(key, audience, ct);
        }
    }

    /// <summary>Checks the grammar, that <c>preview</c> is only on a previewable key, and that a named plan exists.</summary>
    private async Task ValidateAsync(FeatureDefinition feature, string audience, CancellationToken ct)
    {
        if (!FeatureAudience.TryParse(audience, out var parsed))
        {
            throw new FeatureAccessException("Audience");
        }

        if (parsed.Level == AudienceLevel.Preview && !feature.Previewable)
        {
            throw new FeatureAccessException("Audience");
        }

        if (parsed.PlanKey is { } planKey && !(await plans.ListAsync(ct)).Any(p => string.Equals(p.Key, planKey, StringComparison.Ordinal)))
        {
            throw new FeatureAccessException("Audience");
        }
    }

    private sealed record Row(string FeatureKey, string Audience);
}
