using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Access;

/// <summary>An acceptance request named a feature or a language the ledger does not know.</summary>
public sealed class FeatureAcceptanceException(string code) : ArgumentException(code)
{
    public string Code { get; } = code;
}

/// <summary>
/// The switch-on ledger's memory (N1): when the owner last accepted each feature, per language. Acceptance is the owner's
/// word that the feature works on a phone in that language; it is not a gate, and it never changes who can use the feature.
/// </summary>
public sealed class FeatureAcceptanceStore(IMySqlDb db, TimeProvider time)
{
    /// <summary>The languages the owner accepts in. The "done" definition names English and Arabic.</summary>
    public static readonly IReadOnlyList<string> Languages = ["en", "ar"];

    /// <summary>Every acceptance on record, keyed by feature then language. Rows for keys that left the catalog are skipped by the caller.</summary>
    public async Task<IReadOnlyDictionary<string, IReadOnlyDictionary<string, DateTime>>> GetAllAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<Row>("SELECT feature_key AS FeatureKey, language AS Language, accepted_utc AS AcceptedUtc FROM feature_acceptance", null, ct: ct);
        return rows
            .GroupBy(r => r.FeatureKey, StringComparer.Ordinal)
            .ToDictionary(
                g => g.Key,
                g => (IReadOnlyDictionary<string, DateTime>)g.ToDictionary(r => r.Language, r => DateTime.SpecifyKind(r.AcceptedUtc, DateTimeKind.Utc), StringComparer.Ordinal),
                StringComparer.Ordinal
            );
    }

    /// <summary>Records "accepted now" for one feature in one language (a second accept moves the date forward).</summary>
    public async Task AcceptAsync(string featureKey, string language, CancellationToken ct = default)
    {
        Check(featureKey, language);
        await db.ExecuteAsync(
            "INSERT INTO feature_acceptance (feature_key, language, accepted_utc) VALUES (@featureKey, @language, @now) "
                + "ON DUPLICATE KEY UPDATE accepted_utc = VALUES(accepted_utc)",
            new { featureKey, language, now = time.GetUtcNow().UtcDateTime },
            ct
        );
    }

    /// <summary>Takes the acceptance back (the owner found a problem after all).</summary>
    public async Task RevokeAsync(string featureKey, string language, CancellationToken ct = default)
    {
        Check(featureKey, language);
        await db.ExecuteAsync("DELETE FROM feature_acceptance WHERE feature_key = @featureKey AND language = @language", new { featureKey, language }, ct);
    }

    private static void Check(string featureKey, string language)
    {
        if (FeatureCatalog.Find(featureKey) is null)
        {
            throw new FeatureAcceptanceException("Feature");
        }

        if (!Languages.Contains(language, StringComparer.Ordinal))
        {
            throw new FeatureAcceptanceException("Language");
        }
    }

    private sealed record Row(string FeatureKey, string Language, DateTime AcceptedUtc);
}
