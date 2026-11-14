using System.Text.Encodings.Web;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Settings;

public sealed class SiteSettingsService(IMySqlDb db, IDomainEventPublisher events) : ISiteSettingsService
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        // Keep Arabic readable in the stored JSON; it is never emitted into HTML from here.
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private volatile SiteSettings? _cached;

    public async Task<SiteSettings> GetAsync(CancellationToken ct = default)
    {
        if (_cached is { } cached)
        {
            return cached;
        }

        var json = await db.QuerySingleOrDefaultAsync<string>("SELECT json FROM site_settings WHERE id = 1", ct: ct);
        var loaded = json is null ? new SiteSettings() : JsonSerializer.Deserialize<SiteSettings>(json, Json) ?? new SiteSettings();
        _cached = loaded;
        return loaded;
    }

    public async Task SaveAsync(SiteSettings settings, CancellationToken ct = default)
    {
        await db.ExecuteAsync(
            """
            INSERT INTO site_settings (id, json, updated_utc) VALUES (1, @json, @now) AS new
            ON DUPLICATE KEY UPDATE json = new.json, updated_utc = new.updated_utc
            """,
            new { json = JsonSerializer.Serialize(settings, Json), now = DateTime.UtcNow },
            ct
        );
        _cached = settings;
        await events.PublishAsync(new SiteSettingsChanged(settings, DateTime.UtcNow), ct);
    }
}
