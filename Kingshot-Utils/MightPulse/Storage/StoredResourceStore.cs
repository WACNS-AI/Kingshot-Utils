using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Privacy;

namespace Kingshot_Utils.MightPulse.Storage;

/// <summary>One MightPulse result as kept in MySQL. <see cref="DataTime"/> is when the data itself was current.</summary>
public sealed record StoredCopy(
    string Key,
    string Json,
    MightPulseStatus Status,
    DateTimeOffset FetchedUtc,
    int DataAgeSeconds,
    int? ApiKeyId,
    long? RefreshedByUserId
)
{
    public DateTimeOffset DataTime => FetchedUtc - TimeSpan.FromSeconds(DataAgeSeconds);
}

public sealed record StoredStats(int Count, long TotalBytes, DateTimeOffset? Oldest, DateTimeOffset? Newest);

public sealed record KindCount(string Kind, int Count);

/// <summary>
/// The stored copies of MightPulse data: the source of truth the pages are served from. Every saved copy also feeds the
/// name-search index and the daily history (when they are registered). A copy of a player on the removal list (when one is registered) is not saved.
/// </summary>
[ListsPlayers(PrivacySurface.Profile)]
public sealed class StoredResourceStore(
    IMySqlDb db,
    Search.SearchIndex? searchIndex = null,
    Kingshot_Utils.Features.Privacy.IPlayerPrivacy? privacy = null,
    Kingshot_Utils.Features.History.SnapshotRecorder? snapshots = null
)
{
    private const string Columns =
        "resource_key AS ResourceKey, payload AS Payload, status AS Status, fetched_utc AS FetchedUtc, "
        + "data_age_seconds AS DataAgeSeconds, api_key_id AS ApiKeyId, refreshed_by_user_id AS RefreshedByUserId";

    private sealed class Row
    {
        public string ResourceKey { get; set; } = "";
        public string Payload { get; set; } = "";
        public string Status { get; set; } = "";
        public DateTime FetchedUtc { get; set; }
        public int DataAgeSeconds { get; set; }
        public int? ApiKeyId { get; set; }
        public long? RefreshedByUserId { get; set; }

        public StoredCopy ToCopy() =>
            new(
                ResourceKey,
                Payload,
                Enum.TryParse<MightPulseStatus>(Status, out var s) ? s : MightPulseStatus.Ok,
                new DateTimeOffset(DateTime.SpecifyKind(FetchedUtc, DateTimeKind.Utc)),
                DataAgeSeconds,
                ApiKeyId,
                RefreshedByUserId
            );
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
            $"SELECT {Columns} FROM stored_resources WHERE resource_key = @key",
            new { key },
            readOnly: false,
            ct: ct
        );
        return row?.ToCopy();
    }

    /// <summary>The most keys <see cref="GetManyAsync"/> reads in one query.</summary>
    public const int MaxManyKeys = 100;

    /// <summary>
    /// The stored copies of several keys in one <c>IN</c> query (the dossier's player copies, the compare page's sides). Keys with no copy are
    /// simply absent from the result; repeats are read once. Throws for more than <see cref="MaxManyKeys"/> distinct keys.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, StoredCopy>> GetManyAsync(IEnumerable<string> keys, CancellationToken ct = default)
    {
        var distinct = keys.Where(k => !string.IsNullOrEmpty(k)).Distinct(StringComparer.Ordinal).ToList();
        if (distinct.Count == 0)
            return new Dictionary<string, StoredCopy>(StringComparer.Ordinal);
        if (distinct.Count > MaxManyKeys)
            throw new ArgumentOutOfRangeException(nameof(keys), $"At most {MaxManyKeys} keys per read.");
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM stored_resources WHERE resource_key IN @keys",
            new { keys = distinct },
            readOnly: false,
            ct: ct
        );
        return rows.Select(r => r.ToCopy()).ToDictionary(c => c.Key, StringComparer.Ordinal);
    }

    /// <summary>True when a usable (Ok) copy of <paramref name="key"/> is stored. Reads no payload.</summary>
    public async Task<bool> HasOkCopyAsync(string key, CancellationToken ct = default) =>
        await db.QuerySingleOrDefaultAsync<int>(
            "SELECT 1 FROM stored_resources WHERE resource_key = @key AND status = @ok LIMIT 1",
            new { key, ok = MightPulseStatus.Ok.ToString() },
            readOnly: false,
            ct: ct
        ) == 1;

    public async Task SaveAsync(StoredCopy copy, CancellationToken ct = default)
    {
        if (privacy is not null && await IsRemovedPlayerAsync(copy.Key, privacy, ct))
            return;
        await SaveRowAsync(copy, ct);
        if (searchIndex is not null)
            await searchIndex.IndexAsync(copy, ct);
        if (snapshots is not null)
            await snapshots.RecordAsync(copy, ct);
    }

    /// <summary>True for a single-player key (<c>player:governor:{id}</c> or <c>player:uid:{id}</c>) whose player is on the list.</summary>
    private static Task<bool> IsRemovedPlayerAsync(string key, Kingshot_Utils.Features.Privacy.IPlayerPrivacy privacy, CancellationToken ct)
    {
        var parts = key.Split(':', 3);
        if (parts.Length != 3 || parts[0] != "player")
            return Task.FromResult(false);
        return parts[1] switch
        {
            "governor" => privacy.IsOptedOutAsync(parts[2], null, ct).AsTask(),
            "uid" => privacy.IsOptedOutAsync(null, parts[2], ct).AsTask(),
            _ => Task.FromResult(false),
        };
    }

    private Task SaveRowAsync(StoredCopy copy, CancellationToken ct) =>
        db.ExecuteAsync(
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
            },
            ct
        );

    public async Task<bool> DeleteAsync(string key, CancellationToken ct = default) =>
        await db.ExecuteAsync("DELETE FROM stored_resources WHERE resource_key = @key", new { key }, ct) > 0;

    public Task<int> DeleteAllAsync(CancellationToken ct = default) => db.ExecuteAsync("DELETE FROM stored_resources", null, ct);

    public async Task<StoredStats> StatsAsync(CancellationToken ct = default)
    {
        var r = await db.QuerySingleOrDefaultAsync<StatsRow>(
            "SELECT COUNT(*) AS Count, COALESCE(SUM(LENGTH(payload)), 0) AS TotalBytes, MIN(fetched_utc) AS Oldest, MAX(fetched_utc) AS Newest FROM stored_resources",
            readOnly: false,
            ct: ct
        );
        return r is null ? new StoredStats(0, 0, null, null) : new StoredStats(r.Count, r.TotalBytes, ToUtc(r.Oldest), ToUtc(r.Newest));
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
            "SELECT kind AS Kind, COUNT(*) AS Count FROM stored_resources GROUP BY kind ORDER BY COUNT(*) DESC, kind",
            readOnly: false,
            ct: ct
        );
        return rows.Select(r => new KindCount(r.Kind, (int)r.Count)).ToList();
    }

    /// <summary>Newest first. <paramref name="prefix"/> is matched literally against the start of the key.</summary>
    public async Task<IReadOnlyList<StoredCopy>> SearchAsync(string? prefix, int take, CancellationToken ct = default)
    {
        var pattern = string.IsNullOrEmpty(prefix) ? "%" : prefix.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM stored_resources WHERE resource_key LIKE @pattern ESCAPE '\\\\' ORDER BY fetched_utc DESC, resource_key LIMIT @take",
            new { pattern, take = Math.Clamp(take, 1, 1000) },
            ct: ct
        );
        return rows.Select(r => r.ToCopy()).ToList();
    }

    /// <summary>How many copies are stored.</summary>
    public async Task<long> CountAsync(CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<long>("SELECT COUNT(*) FROM stored_resources", ct: ct);

    /// <summary>One page of all stored copies in key order, starting after <paramref name="afterKey"/> (for re-indexing).</summary>
    public async Task<IReadOnlyList<StoredCopy>> PageAsync(string? afterKey, int take, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<Row>(
            $"SELECT {Columns} FROM stored_resources WHERE resource_key > @afterKey ORDER BY resource_key LIMIT @take",
            new { afterKey = afterKey ?? "", take = Math.Clamp(take, 1, 1000) },
            ct: ct
        );
        return rows.Select(r => r.ToCopy()).ToList();
    }

    /// <summary>Keys of copies fetched before <paramref name="olderThanUtc"/>, oldest first.</summary>
    public Task<IReadOnlyList<string>> StaleKeysAsync(DateTimeOffset olderThanUtc, int take, CancellationToken ct = default) =>
        db.QueryAsync<string>(
            "SELECT resource_key FROM stored_resources WHERE fetched_utc < @cutoff ORDER BY fetched_utc LIMIT @take",
            new { cutoff = olderThanUtc.UtcDateTime, take = Math.Clamp(take, 1, 10_000) },
            ct: ct
        );

    private static DateTimeOffset? ToUtc(DateTime? d) => d is { } v ? new DateTimeOffset(DateTime.SpecifyKind(v, DateTimeKind.Utc)) : null;
}
