using Kingshot_Utils.Data;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>One MightPulse result as kept in MySQL. <see cref="DataTime"/> is when the data itself was current.</summary>
public sealed record StoredCopy(
    string Key,
    string Json,
    MightPulseStatus Status,
    DateTimeOffset FetchedUtc,
    int DataAgeSeconds,
    int? ApiKeyId,
    long? RefreshedByUserId)
{
    public DateTimeOffset DataTime => FetchedUtc - TimeSpan.FromSeconds(DataAgeSeconds);
}

public sealed record StoredStats(int Count, long TotalBytes, DateTimeOffset? Oldest, DateTimeOffset? Newest);

public sealed record KindCount(string Kind, int Count);

/// <summary>The stored copies of MightPulse data: the source of truth the pages are served from.</summary>
public sealed class StoredResourceStore(IMySqlDb db)
{
    private const string Columns =
        "resource_key AS ResourceKey, payload AS Payload, status AS Status, fetched_utc AS FetchedUtc, " +
        "data_age_seconds AS DataAgeSeconds, api_key_id AS ApiKeyId, refreshed_by_user_id AS RefreshedByUserId";

    private sealed class Row
    {
        public string ResourceKey { get; set; } = "";
        public string Payload { get; set; } = "";
        public string Status { get; set; } = "";
        public DateTime FetchedUtc { get; set; }
        public int DataAgeSeconds { get; set; }
        public int? ApiKeyId { get; set; }
        public long? RefreshedByUserId { get; set; }

        public StoredCopy ToCopy() => new(
            ResourceKey, Payload,
            Enum.TryParse<MightPulseStatus>(Status, out var s) ? s : MightPulseStatus.Ok,
            new DateTimeOffset(DateTime.SpecifyKind(FetchedUtc, DateTimeKind.Utc)),
            DataAgeSeconds, ApiKeyId, RefreshedByUserId);
    }

    private sealed class StatsRow
    {
        public int Count { get; set; }
        public long TotalBytes { get; set; }
        public DateTime? Oldest { get; set; }
        public DateTime? Newest { get; set; }
    }

    public async Task<StoredCopy?> GetAsync(string key, CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<Row>(
            $"SELECT {Columns} FROM stored_resources WHERE resource_key = @key", new { key }, readOnly: false, ct: ct);
        return row?.ToCopy();
    }

    public Task SaveAsync(StoredCopy copy, CancellationToken ct = default) => db.ExecuteAsync(
        """
        INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc, data_age_seconds, api_key_id, refreshed_by_user_id)
        VALUES (@key, @kind, @payload, @status, @fetched, @age, @apiKeyId, @userId) AS new
        ON DUPLICATE KEY UPDATE kind = new.kind, payload = new.payload, status = new.status, fetched_utc = new.fetched_utc,
            data_age_seconds = new.data_age_seconds, api_key_id = new.api_key_id, refreshed_by_user_id = new.refreshed_by_user_id
        """,
        new
        {
            key = copy.Key,
            kind = copy.Key.Split(':', 2)[0],
            payload = copy.Json,
            status = copy.Status.ToString(),
            fetched = copy.FetchedUtc.UtcDateTime,
            age = copy.DataAgeSeconds,
            apiKeyId = copy.ApiKeyId,
            userId = copy.RefreshedByUserId,
        }, ct);

    public async Task<bool> DeleteAsync(string key, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM stored_resources WHERE resource_key = @key", new { key }, ct) > 0;

    public Task<int> DeleteAllAsync(CancellationToken ct = default) => db.ExecuteAsync("DELETE FROM stored_resources", null, ct);

    public async Task<StoredStats> StatsAsync(CancellationToken ct = default)
    {
        var r = await db.QuerySingleOrDefaultAsync<StatsRow>(
            "SELECT COUNT(*) AS Count, COALESCE(SUM(LENGTH(payload)), 0) AS TotalBytes, MIN(fetched_utc) AS Oldest, MAX(fetched_utc) AS Newest FROM stored_resources",
            readOnly: false, ct: ct);
        return r is null
            ? new StoredStats(0, 0, null, null)
            : new StoredStats(r.Count, r.TotalBytes, ToUtc(r.Oldest), ToUtc(r.Newest));
    }

    private sealed class KindRow
    {
        public string Kind { get; set; } = "";
        public long Count { get; set; }
    }

    /// <summary>How many copies are stored per kind (the key's first segment), most first.</summary>
    public async Task<IReadOnlyList<KindCount>> KindCountsAsync(CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<KindRow>(
            "SELECT kind AS Kind, COUNT(*) AS Count FROM stored_resources GROUP BY kind ORDER BY COUNT(*) DESC, kind", readOnly: false, ct: ct);
        return rows.Select(r => new KindCount(r.Kind, (int)r.Count)).ToList();
    }

    /// <summary>Newest first. <paramref name="prefix"/> is matched literally against the start of the key.</summary>
    public async Task<IReadOnlyList<StoredCopy>> SearchAsync(string? prefix, int take, CancellationToken ct = default)
    {
        var pattern = string.IsNullOrEmpty(prefix)
            ? "%"
            : prefix.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM stored_resources WHERE resource_key LIKE @pattern ESCAPE '\\\\' ORDER BY fetched_utc DESC, resource_key LIMIT @take",
            new { pattern, take = Math.Clamp(take, 1, 1000) }, ct: ct);
        return rows.Select(r => r.ToCopy()).ToList();
    }

    private static DateTimeOffset? ToUtc(DateTime? d) =>
        d is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;
}
