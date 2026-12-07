using System.Text.Json;
using Dapper;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Secrets;

namespace Kingshot_Utils.Settings;

/// <summary>The result of saving a batch (one group form): either every change was saved, or none was and <see cref="Errors"/> lists every invalid field.</summary>
public sealed record SettingsBatchResult(IReadOnlyDictionary<string, SettingResult> Errors, int Saved)
{
    public bool Ok => Errors.Count == 0;
}

/// <summary>
/// The catalog store (<c>app_settings</c>, one row per overridden key). All rows are read together and cached for
/// <see cref="CacheLifetime"/>; a write updates this node's copy at once and other nodes see it when theirs expires.
/// </summary>
public sealed class AppSettings : ISettings
{
    internal static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(15);
    public const string RetiredBy = "system:retired";

    private readonly IMySqlDb _db;
    private readonly IDomainEventPublisher _events;
    private readonly ISecretProtector _protector;
    private readonly TimeProvider _clock;
    private readonly ILogger<AppSettings>? _logger;
    private readonly AuditLog? _audit;
    private readonly IHttpContextAccessor? _http;
    private readonly IReadOnlyDictionary<string, SettingDef> _defs;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile Cache? _cache;
    private int _refreshing;

    private sealed record Row(object Value, DateTime UpdatedUtc, string? UpdatedBy);

    /// <summary>Rows: the usable values. Existing: every key that has a stored row, usable or not (a reset must delete an unreadable row too).</summary>
    private sealed record Cache(IReadOnlyDictionary<string, Row> Rows, IReadOnlySet<string> Existing, DateTimeOffset ExpiresAt);

    private sealed record StoredRow(string Setting_Key, string Value_Json, DateTime Updated_Utc, string? Updated_By);

    public AppSettings(
        IMySqlDb db,
        IDomainEventPublisher events,
        ISecretProtector protector,
        IEnumerable<SettingDef> defs,
        TimeProvider? time = null,
        ILogger<AppSettings>? logger = null,
        AuditLog? audit = null,
        IHttpContextAccessor? http = null
    )
    {
        _db = db;
        _events = events;
        _protector = protector;
        _clock = time ?? TimeProvider.System;
        _logger = logger;
        _audit = audit;
        _http = http;
        _defs = defs.ToDictionary(d => d.Key, StringComparer.Ordinal);
    }

    public async Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default)
    {
        var def = Def(key.Key);
        var cache = await LoadAsync(ct);
        return SettingValues.Coerce<T>(Effective(def, cache));
    }

    public T Current<T>(SettingKey<T> key)
    {
        var def = Def(key.Key);
        var cache = _cache;
        if ((cache is null || cache.ExpiresAt <= _clock.GetUtcNow()) && Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
            _ = RefreshAsync();
        return SettingValues.Coerce<T>(Effective(def, cache));
    }

    public async Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default)
    {
        var batch = await SetManyAsync(new Dictionary<string, string> { [key] = json }, by, ct);
        return batch.Errors.TryGetValue(key, out var error) ? error : SettingResult.Success;
    }

    /// <summary>
    /// Saves several settings together: every value is checked first and nothing is written if any is invalid. A value equal to
    /// the current effective one is skipped; a value equal to the default removes the override.
    /// </summary>
    public async Task<SettingsBatchResult> SetManyAsync(IReadOnlyDictionary<string, string> changes, string? by, CancellationToken ct = default, bool validateOnly = false)
    {
        var errors = new Dictionary<string, SettingResult>();
        var parsed = new List<(SettingDef Def, object Value)>();
        foreach (var (key, json) in changes)
        {
            if (!_defs.TryGetValue(key, out var def))
            {
                errors[key] = SettingResult.Fail(SettingValues.ErrUnknownKey);
                continue;
            }

            if (def.Retired)
            {
                errors[key] = SettingResult.Fail(SettingValues.ErrRetired);
                continue;
            }

            var (value, error) = SettingValues.Parse(def, json);
            if (error is not null)
                errors[key] = error;
            else
                parsed.Add((def, value!));
        }

        if (errors.Count > 0 || validateOnly)
            return new SettingsBatchResult(errors, 0);

        var applied = await ApplyAsync(parsed.Select(p => (p.Def, (object?)p.Value)).ToList(), by, ct);
        return new SettingsBatchResult(errors, applied);
    }

    public async Task ResetAsync(string key, string? by, CancellationToken ct = default)
    {
        var def = _defs.TryGetValue(key, out var found) ? found : throw new KeyNotFoundException($"'{key}' is not a catalog setting.");
        await ApplyAsync([(def, null)], by, ct);
    }

    public async Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default)
    {
        var cache = await LoadAsync(ct);
        return _defs
            .Values.Where(d => !d.Retired)
            .Where(d => group is null || d.Group == group)
            .Where(d => string.IsNullOrWhiteSpace(query) || d.Key.Contains(query.Trim(), StringComparison.OrdinalIgnoreCase))
            .OrderBy(d => d.Group, StringComparer.Ordinal)
            .ThenBy(d => d.Key, StringComparer.Ordinal)
            .Select(d =>
            {
                var row = cache.Rows.GetValueOrDefault(d.Key);
                return new SettingState(d, d.Sensitive ? null : row?.Value ?? d.Default, d.Default, row is not null, row?.UpdatedUtc, row?.UpdatedBy);
            })
            .ToList();
    }

    /// <summary>Keys that have a stored row, read straight from the database (the retired sweep).</summary>
    internal async Task<IReadOnlyList<string>> StoredKeysAsync(CancellationToken ct) =>
        (await _db.QueryAsync<string>("SELECT setting_key FROM app_settings", ct: ct)).ToList();

    private SettingDef Def(string key) =>
        _defs.TryGetValue(key, out var def) ? def : throw new KeyNotFoundException($"'{key}' is not a catalog setting.");

    private static object Effective(SettingDef def, Cache? cache) =>
        !def.Retired && cache?.Rows.TryGetValue(def.Key, out var row) == true ? row.Value : def.Default;

    private async Task RefreshAsync()
    {
        try
        {
            await LoadAsync(CancellationToken.None, force: true);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Catalog settings could not be read; the last values stay in force");
            // Retry after the cache lifetime, not on every request.
            if (_cache is { } old)
                _cache = old with { ExpiresAt = _clock.GetUtcNow() + CacheLifetime };
        }
        finally
        {
            Interlocked.Exchange(ref _refreshing, 0);
        }
    }

    private async Task<Cache> LoadAsync(CancellationToken ct, bool force = false)
    {
        if (!force && _cache is { } c && c.ExpiresAt > _clock.GetUtcNow())
            return c;
        await _gate.WaitAsync(ct);
        try
        {
            if (!force && _cache is { } c2 && c2.ExpiresAt > _clock.GetUtcNow())
                return c2;
            return await ReadAllAsync(ct);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Reads every row and replaces the cache. The caller holds the gate.</summary>
    private async Task<Cache> ReadAllAsync(CancellationToken ct)
    {
        var rows = await _db.QueryAsync<StoredRow>(
            "SELECT setting_key AS Setting_Key, value_json AS Value_Json, updated_utc AS Updated_Utc, updated_by AS Updated_By FROM app_settings",
            ct: ct
        );
        var map = new Dictionary<string, Row>(StringComparer.Ordinal);
        var existing = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            existing.Add(r.Setting_Key);
            if (!_defs.TryGetValue(r.Setting_Key, out var def))
                continue;
            if (TryRead(def, r.Value_Json) is { } value)
                map[def.Key] = new Row(value, r.Updated_Utc, r.Updated_By);
        }

        return _cache = new Cache(map, existing, _clock.GetUtcNow() + CacheLifetime);
    }

    private object? TryRead(SettingDef def, string stored)
    {
        try
        {
            var json = stored;
            if (def.Sensitive)
            {
                using var doc = JsonDocument.Parse(stored);
                var plain = doc.RootElement.TryGetProperty("enc", out var enc) && enc.GetString() is { } cipher
                    ? _protector.Unprotect(SecretPurposes.Setting, cipher)
                    : null;
                if (plain is null)
                {
                    _logger?.LogWarning("The stored value of setting {Key} could not be decrypted; the default applies", def.Key);
                    return null;
                }

                json = plain;
            }

            var (value, error) = SettingValues.Parse(def, json);
            if (error is null)
                return value;
            _logger?.LogWarning("The stored value of setting {Key} is no longer valid ({Error}); the default applies", def.Key, error.ErrorKey);
            return null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            _logger?.LogWarning(ex, "The stored value of setting {Key} could not be read; the default applies", def.Key);
            return null;
        }
    }

    /// <summary>Writes the changes in one transaction (a null value is a reset), then updates the cache, the audit log and raises the events.</summary>
    private async Task<int> ApplyAsync(IReadOnlyList<(SettingDef Def, object? Value)> changes, string? by, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        var done = new List<(SettingDef Def, object Old, object New, bool Reset)>();
        try
        {
            var cache = await ReadAllAsync(ct);
            var now = _clock.GetUtcNow().UtcDateTime;
            var writes = new List<(SettingDef Def, object? Value, object Old)>();
            foreach (var (def, value) in changes)
            {
                var old = Effective(def with { Retired = false }, cache);
                var hasRow = cache.Existing.Contains(def.Key);
                if (value is null)
                {
                    if (hasRow)
                        writes.Add((def, null, old));
                }
                else if (SettingValues.Same(def, value, def.Default))
                {
                    if (hasRow)
                        writes.Add((def, null, old));
                }
                else if (!cache.Rows.ContainsKey(def.Key) || !SettingValues.Same(def, value, old))
                {
                    writes.Add((def, value, old));
                }
            }

            if (writes.Count > 0)
            {
                await _db.InTransactionAsync(
                    async (conn, tx) =>
                    {
                        foreach (var (def, value, _) in writes)
                        {
                            if (value is null)
                                await conn.ExecuteAsync("DELETE FROM app_settings WHERE setting_key = @key", new { key = def.Key }, tx);
                            else
                                await conn.ExecuteAsync(
                                    """
                                    INSERT INTO app_settings (setting_key, value_json, updated_utc, updated_by) VALUES (@key, @json, @now, @by) AS new
                                    ON DUPLICATE KEY UPDATE value_json = new.value_json, updated_utc = new.updated_utc, updated_by = new.updated_by
                                    """,
                                    new { key = def.Key, json = Stored(def, value), now, by = Cap(by) },
                                    tx
                                );
                        }
                    },
                    ct
                );

                var rows = new Dictionary<string, Row>(cache.Rows, StringComparer.Ordinal);
                var existing = new HashSet<string>(cache.Existing, StringComparer.Ordinal);
                foreach (var (def, value, old) in writes)
                {
                    if (value is null)
                    {
                        rows.Remove(def.Key);
                        existing.Remove(def.Key);
                    }
                    else
                    {
                        rows[def.Key] = new Row(value, now, Cap(by));
                        existing.Add(def.Key);
                    }

                    done.Add((def, old, value ?? def.Default, value is null));
                }

                _cache = new Cache(rows, existing, cache.ExpiresAt);
            }
        }
        finally
        {
            _gate.Release();
        }

        foreach (var (def, old, @new, reset) in done)
        {
            await AuditAsync(def, old, @new, reset, by);
            await _events.PublishAsync(new SettingChanged(def.Key, old, @new, _clock.GetUtcNow().UtcDateTime), ct);
        }

        return done.Count;
    }

    private string Stored(SettingDef def, object value)
    {
        var json = SettingValues.ToJson(def, value);
        return def.Sensitive ? JsonSerializer.Serialize(new { enc = _protector.Protect(SecretPurposes.Setting, json) }, SettingValues.Options) : json;
    }

    private async Task AuditAsync(SettingDef def, object old, object @new, bool reset, string? by)
    {
        if (_audit is null)
            return;
        var details = def.Sensitive ? "changed" : $"{SettingValues.ToJson(def, old)} -> {SettingValues.ToJson(def, @new)}";
        await _audit.WriteAsync(_http?.HttpContext, reset ? "setting.reset" : "setting.set", def.Key, by is null ? details : $"{details}; by {by}");
    }

    private static string? Cap(string? by) => by is { Length: > 60 } ? by[..60] : by;
}
