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

    /// <summary>Saves the audience for a catalog feature. Throws <see cref="ArgumentException"/> for an unknown feature and <see cref="FeatureAccessException"/> for a bad audience.</summary>
    public async Task SaveAsync(string featureKey, string audience, CancellationToken ct = default)
    {
        if (FeatureCatalog.Find(featureKey) is null)
        {
            throw new ArgumentException("Unknown feature.", nameof(featureKey));
        }

        await ValidateAsync(audience, ct);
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

    private async Task ValidateAsync(string audience, CancellationToken ct)
    {
        if (audience is Audiences.Everyone or Audiences.SignedIn or Audiences.Owner or Audiences.Off)
        {
            return;
        }

        if (
            audience.Length <= Audiences.MaxLength
            && Audiences.PlanKeyOf(audience) is { } planKey
            && (await plans.ListAsync(ct)).Any(p => string.Equals(p.Key, planKey, StringComparison.Ordinal))
        )
        {
            return;
        }

        throw new FeatureAccessException("Audience");
    }

    private sealed record Row(string FeatureKey, string Audience);
}
