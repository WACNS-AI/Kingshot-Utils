using Kingshot_Utils.Data;

namespace Kingshot_Utils.MightPulse.Keys;

/// <summary>
/// One-time move of the configured <c>MightPulse:ApiKey</c> into the key table. After it has run once (or found keys already
/// stored) a persistent marker is set and configuration is ignored for keys, so a key the owner deleted is not brought back.
/// </summary>
public sealed class ApiKeyImporter(ApiKeyStore store, IConfiguration config, IMySqlDb db)
{
    public const string ImportedLabel = "Imported from configuration";
    public const string FlagName = "api-keys-imported";

    public async Task<bool> ImportIfEmptyAsync(CancellationToken ct = default)
    {
        if (await db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_flags WHERE name = @name", new { name = FlagName }, ct) > 0)
            return false;

        if ((await store.ListAsync(ct)).Count > 0)
        {
            await SetFlagAsync(ct); // an install that already has keys: the import is done as far as configuration goes
            return false;
        }

        var key = config[$"{MightPulseOptions.SectionName}:ApiKey"]?.Trim();
        if (string.IsNullOrEmpty(key))
            return false;

        try
        {
            await store.AddAsync(ImportedLabel, key, ct);
        }
        catch (DuplicateApiKeyException)
        {
            // Another instance finished inserting the configured key during startup.
            await SetFlagAsync(ct);
            return false;
        }
        await SetFlagAsync(ct);
        return true;
    }

    private Task SetFlagAsync(CancellationToken ct) =>
        db.ExecuteAsync("INSERT IGNORE INTO app_flags (name, set_utc) VALUES (@name, UTC_TIMESTAMP(6))", new { name = FlagName }, ct);
}
