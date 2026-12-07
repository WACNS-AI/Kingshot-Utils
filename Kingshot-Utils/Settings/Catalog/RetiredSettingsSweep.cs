namespace Kingshot_Utils.Settings;

/// <summary>
/// At start, deletes the stored override of every retired catalog key through <see cref="ISettings.ResetAsync"/> (so the audit log shows
/// the purge). Idempotent; a failure is logged and never stops the site from starting.
/// </summary>
public sealed class RetiredSettingsSweep(AppSettings settings, IEnumerable<SettingDef> defs, ILogger<RetiredSettingsSweep> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken ct)
    {
        try
        {
            await RunAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "The retired settings sweep failed; it runs again at the next start");
        }
    }

    public async Task<int> RunAsync(CancellationToken ct)
    {
        var retired = defs.Where(d => d.Retired).Select(d => d.Key).ToHashSet(StringComparer.Ordinal);
        if (retired.Count == 0)
            return 0;
        var swept = 0;
        foreach (var key in (await settings.StoredKeysAsync(ct)).Where(retired.Contains))
        {
            await settings.ResetAsync(key, AppSettings.RetiredBy, ct);
            swept++;
        }

        return swept;
    }

    public Task StopAsync(CancellationToken ct) => Task.CompletedTask;
}
