using System.Runtime.ExceptionServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Settings;

public sealed class SiteSettingsService(IMySqlDb db, IDomainEventPublisher events, TimeProvider? time = null) : ISiteSettingsService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // Keep Arabic readable in the stored JSON; it is never emitted into HTML from here.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    internal static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(15);

    /// <summary>After a failed load, reads rethrow the same failure for this long without asking the database again.</summary>
    internal static readonly TimeSpan FailureLifetime = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _clock = time ?? TimeProvider.System;
    private readonly SemaphoreSlim _cacheGate = new(1, 1);
    private volatile CacheEntry? _cached;
    private volatile FailedLoad? _failed;

    private sealed record CacheEntry(SiteSettings Settings, DateTimeOffset ExpiresAt);

    private sealed record FailedLoad(ExceptionDispatchInfo Error, DateTimeOffset RetryAt);

    /// <summary>The last settings loaded, even when expired; null when none has been loaded. Never reads the database.</summary>
    public SiteSettings? Peek() => _cached?.Settings;

    public async Task<SiteSettings> GetAsync(CancellationToken ct = default)
    {
        if (_cached is { } cached && cached.ExpiresAt > _clock.GetUtcNow())
            return cached.Settings;
        ThrowIfFailedRecently();

        await _cacheGate.WaitAsync(ct);
        try
        {
            var now = _clock.GetUtcNow();
            if (_cached is { } current && current.ExpiresAt > now)
                return current.Settings;
            ThrowIfFailedRecently();

            string? json;
            try
            {
                json = await db.QuerySingleOrDefaultAsync<string>("SELECT json FROM site_settings WHERE id = 1", ct: ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _failed = new(ExceptionDispatchInfo.Capture(ex), now + FailureLifetime);
                throw;
            }

            var loaded = json is null ? new SiteSettings() : Load(json);
            _failed = null;
            _cached = new(loaded, now + CacheLifetime);
            return loaded;
        }
        finally
        {
            _cacheGate.Release();
        }
    }

    private void ThrowIfFailedRecently()
    {
        if (_failed is { } failed && _clock.GetUtcNow() < failed.RetryAt)
            failed.Error.Throw();
    }

    /// <summary>
    /// A stored row written before per-language names existed has no <c>localizedSiteNames</c> key. It keeps its own name
    /// and gets no language names: the record's default ({ar}) is only for a fresh install with no stored row.
    /// </summary>
    private static SiteSettings Load(string json)
    {
        var settings = JsonSerializer.Deserialize<SiteSettings>(json, Json) ?? new SiteSettings();
        using var doc = JsonDocument.Parse(json);
        var hasLocalizedNames =
            doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty("localizedSiteNames", out _);
        return hasLocalizedNames ? settings : settings with { LocalizedSiteNames = new Dictionary<string, string>() };
    }

    public async Task SaveAsync(SiteSettings settings, CancellationToken ct = default)
    {
        await _cacheGate.WaitAsync(ct);
        try
        {
            await db.ExecuteAsync(
                """
                INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, @now) AS new
                ON DUPLICATE KEY UPDATE json = new.json, updated_utc = new.updated_utc
                """,
                new { json = JsonSerializer.Serialize(settings, Json), now = DateTime.UtcNow },
                ct
            );
            _cached = new(settings, _clock.GetUtcNow() + CacheLifetime);
        }
        finally
        {
            _cacheGate.Release();
        }

        await events.PublishAsync(new SiteSettingsChanged(settings, DateTime.UtcNow), ct);
    }
}
