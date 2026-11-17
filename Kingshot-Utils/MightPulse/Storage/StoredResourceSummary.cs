using Kingshot_Utils.Data;

namespace Kingshot_Utils.MightPulse.Storage;

public sealed record StoredKindSummary(string Kind, long Count);

public sealed record StoredSummary(long Count, IReadOnlyList<StoredKindSummary> Kinds, DateTimeOffset? Oldest, DateTimeOffset? Newest);

/// <summary>
/// Admin totals read only kind and fetched_utc, covered by ix_stored_resources_kind_fetched.
/// A singleton caches the result for a minute and serializes refreshes, so simultaneous page loads share one scan.
/// Payload sizes are deliberately excluded: calculating them reads every stored JSON document.
/// </summary>
public sealed class StoredResourceSummary(IMySqlDb db, TimeProvider time) : IDisposable
{
    private readonly SemaphoreSlim _refresh = new(1, 1);
    private StoredSummary? _cached;
    private DateTimeOffset _expires;

    public async Task<StoredSummary> GetAsync(CancellationToken ct = default)
    {
        await _refresh.WaitAsync(ct);
        try
        {
            if (_cached is not null && time.GetUtcNow() < _expires)
                return _cached;

            var rows = await db.QueryAsync<SummaryRow>(
                "SELECT kind AS Kind, COUNT(*) AS Count, MIN(fetched_utc) AS Oldest, MAX(fetched_utc) AS Newest "
                    + "FROM stored_resources GROUP BY kind",
                ct: ct
            );
            _cached = new StoredSummary(
                rows.Sum(r => r.Count),
                rows.OrderByDescending(r => r.Count)
                    .ThenBy(r => r.Kind, StringComparer.Ordinal)
                    .Select(r => new StoredKindSummary(r.Kind, r.Count))
                    .ToArray(),
                ToUtc(rows.Select(r => r.Oldest).Min()),
                ToUtc(rows.Select(r => r.Newest).Max())
            );
            _expires = time.GetUtcNow().AddMinutes(1);
            return _cached;
        }
        finally
        {
            _refresh.Release();
        }
    }

    private sealed class SummaryRow
    {
        public string Kind { get; set; } = "";
        public long Count { get; set; }
        public DateTime? Oldest { get; set; }
        public DateTime? Newest { get; set; }
    }

    private static DateTimeOffset? ToUtc(DateTime? value) =>
        value is { } date ? new DateTimeOffset(DateTime.SpecifyKind(date, DateTimeKind.Utc)) : null;

    public void Dispose() => _refresh.Dispose();
}
