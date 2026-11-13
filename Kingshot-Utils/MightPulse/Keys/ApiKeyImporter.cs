namespace Kingshot_Utils.MightPulse.Keys;

/// <summary>One-time move of the configured <c>MightPulse:ApiKey</c> into the key table.</summary>
public sealed class ApiKeyImporter(ApiKeyStore store, IConfiguration config)
{
    public const string ImportedLabel = "Imported from configuration";

    public async Task<bool> ImportIfEmptyAsync(CancellationToken ct = default)
    {
        var key = config[$"{MightPulseOptions.SectionName}:ApiKey"]?.Trim();
        if (string.IsNullOrEmpty(key)) return false;
        if ((await store.ListAsync(ct)).Count > 0) return false;
        await store.AddAsync(ImportedLabel, key, ct);
        return true;
    }
}
