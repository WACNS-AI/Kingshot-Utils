using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Channels;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Images;

/// <summary>An image ready to send: its bytes, type and when they were fetched.</summary>
public sealed record StoredImage(byte[] Bytes, string ContentType, DateTimeOffset FetchedUtc);

/// <summary>
/// Keeps game images in the database and hands pages a link to our own <c>/img/&lt;hash&gt;</c> instead of the source
/// URL. <see cref="Local"/> is called while a page is built: it returns the link at once and records the source in the
/// background. The bytes are fetched on the first request for the image (only from the owner's allowed hosts, only
/// raster images, within the size limit) and fetched again after <see cref="SiteSettings.ImageRefreshDays"/>.
/// </summary>
public sealed class ImageStore(
    IMySqlDb db,
    IHttpClientFactory http,
    ISiteSettingsService settings,
    TimeProvider time,
    SettingsSnapshot snapshot,
    ILogger<ImageStore>? logger = null
) : BackgroundService
{
    public const string ClientName = "images";
    public const string PathPrefix = "/img/";
    public const int HashLength = 40;
    public const int MaxSourceLength = 1024;

    /// <summary>A failed fetch is not tried again for this long, so a dead image does not cost a request per view.</summary>
    public static readonly TimeSpan RetryFailedAfter = TimeSpan.FromHours(1);

    private const int KnownLimit = 200_000;

    private readonly ConcurrentDictionary<string, string> _known = new(StringComparer.Ordinal);

    /// <summary>
    /// Links waiting to be recorded. The queue is capped by <see cref="SiteSettings.ImageQueueLimit"/>, checked by
    /// <see cref="TryQueue"/>; the channel itself is sized for the largest value the owner may set.
    /// </summary>
    private readonly Channel<(string Hash, string Source)> _pending = Channel.CreateBounded<(string, string)>(
        new BoundedChannelOptions(SiteSettings.MaxImageQueueLimit) { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite }
    );
    private readonly Lock _queueGate = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _fetching = new(StringComparer.Ordinal);

    public static string Hash(string source) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source)))[..HashLength];

    public static bool IsHash(string? s) => s is { Length: HashLength } && s.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>Our link for an absolute http(s) image URL, or null for anything else.</summary>
    public string? Local(string? source)
    {
        if (
            string.IsNullOrWhiteSpace(source)
            || source.Length > MaxSourceLength
            || !Uri.TryCreate(source.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || uri.UserInfo.Length > 0
        )
            return null;
        var url = uri.AbsoluteUri;
        var hash = Hash(url);
        if (_known.Count > KnownLimit)
            _known.Clear(); // only saves writes: rows already stored are skipped by INSERT IGNORE
        if (_known.TryAdd(hash, url) && !TryQueue((hash, url)))
            _known.TryRemove(hash, out _); // dropped while the queue was full: forget it so a later view queues it again
        return PathPrefix + hash;
    }

    /// <summary>
    /// Queues a link unless the queue is full. <c>DropWrite</c> alone reports a dropped write as success, so the count is
    /// checked under a gate: only producers take it, so the count cannot pass the limit between the check and the write.
    /// </summary>
    private bool TryQueue((string Hash, string Source) item)
    {
        lock (_queueGate)
            return _pending.Reader.Count < snapshot.Current.ImageQueueLimit && _pending.Writer.TryWrite(item);
    }

    /// <summary>Links queued and not yet recorded (for tests).</summary>
    internal int PendingCount => _pending.Reader.Count;

    /// <summary>Whether a link is remembered as already queued or stored (for tests).</summary>
    internal bool IsKnown(string hash) => _known.ContainsKey(hash);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => WriteLinksAsync(stoppingToken));

    private async Task WriteLinksAsync(CancellationToken stoppingToken)
    {
        var batch = new List<(string Hash, string Source)>();
        while (await _pending.Reader.WaitToReadAsync(stoppingToken).ConfigureAwait(false))
        {
            while (batch.Count < 500 && _pending.Reader.TryRead(out var item))
                batch.Add(item);
            try
            {
                await RecordAsync(batch, stoppingToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger?.LogWarning(ex, "Recording {Count} image links failed", batch.Count);
            }

            batch.Clear();
        }
    }

    /// <summary>Stores image sources so their links keep working after a restart.</summary>
    internal async Task RecordAsync(IReadOnlyList<(string Hash, string Source)> items, CancellationToken ct)
    {
        if (items.Count == 0)
            return;
        var args = new Dapper.DynamicParameters();
        var values = new List<string>();
        for (var i = 0; i < items.Count; i++)
        {
            values.Add($"(@h{i}, @s{i}, @now)");
            args.Add($"h{i}", items[i].Hash);
            args.Add($"s{i}", items[i].Source);
        }

        args.Add("now", time.GetUtcNow().UtcDateTime);
        await db.ExecuteAsync("INSERT IGNORE INTO images (hash, source_url, created_utc) VALUES " + string.Join(',', values), args, ct)
            .ConfigureAwait(false);
    }

    private sealed class Row
    {
        public string SourceUrl { get; set; } = "";
        public string? ContentType { get; set; }
        public byte[]? Bytes { get; set; }
        public DateTime? FetchedUtc { get; set; }
        public DateTime? FailedUtc { get; set; }
    }

    /// <summary>The image for a link, fetching it first when it is missing or due. Null when unknown or unavailable.</summary>
    public async Task<StoredImage?> GetAsync(string hash, CancellationToken ct)
    {
        if (!IsHash(hash))
            return null;
        var row = await ReadAsync(hash, ct).ConfigureAwait(false);
        var source = row?.SourceUrl ?? (_known.TryGetValue(hash, out var k) ? k : null);
        if (source is null)
            return null;

        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var now = time.GetUtcNow();
        if (Usable(row) is { } current && !Due(current, s, now))
            return current;
        if (row?.FailedUtc is { } failed && now - Utc(failed) < RetryFailedAfter)
            return Usable(row);

        // One fetch per image at a time; the others wait and then read what it stored.
        var gate = _fetching.GetOrAdd(hash, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            row = await ReadAsync(hash, ct).ConfigureAwait(false) ?? row;
            if (Usable(row) is { } fresh && !Due(fresh, s, now))
                return fresh;
            if (row?.FailedUtc is { } lastFailure && time.GetUtcNow() - Utc(lastFailure) < RetryFailedAfter)
                return Usable(row);

            if (await FetchAsync(source, s, ct).ConfigureAwait(false) is { } f)
            {
                await db.ExecuteAsync(
                        "INSERT INTO images (hash, source_url, content_type, bytes, size_bytes, fetched_utc, failed_utc, created_utc) "
                            + "VALUES (@hash, @source, @type, @bytes, @size, @now, NULL, @now) AS new "
                            + "ON DUPLICATE KEY UPDATE content_type = new.content_type, bytes = new.bytes, size_bytes = new.size_bytes, "
                            + "fetched_utc = new.fetched_utc, failed_utc = NULL",
                        new
                        {
                            hash,
                            source,
                            type = f.ContentType,
                            bytes = f.Bytes,
                            size = f.Bytes.Length,
                            now = now.UtcDateTime,
                        },
                        ct
                    )
                    .ConfigureAwait(false);
                return new StoredImage(f.Bytes, f.ContentType, now);
            }

            await db.ExecuteAsync(
                    "INSERT INTO images (hash, source_url, failed_utc, created_utc) VALUES (@hash, @source, @now, @now) AS new "
                        + "ON DUPLICATE KEY UPDATE failed_utc = new.failed_utc",
                    new
                    {
                        hash,
                        source,
                        now = now.UtcDateTime,
                    },
                    ct
                )
                .ConfigureAwait(false);
            return Usable(row); // an older copy beats nothing
        }
        finally
        {
            gate.Release();
            if (gate.CurrentCount == 1)
                _fetching.TryRemove(new KeyValuePair<string, SemaphoreSlim>(hash, gate));
        }
    }

    /// <summary>True when the bytes of a link are stored now (no fetch is started).</summary>
    public async Task<bool> IsStoredAsync(string hash, CancellationToken ct = default) =>
        IsHash(hash) && Usable(await ReadAsync(hash, ct).ConfigureAwait(false)) is not null;

    private Task<Row?> ReadAsync(string hash, CancellationToken ct) =>
        db.QuerySingleOrDefaultAsync<Row>(
            "SELECT source_url AS SourceUrl, content_type AS ContentType, bytes AS Bytes, fetched_utc AS FetchedUtc, failed_utc AS FailedUtc "
                + "FROM images WHERE hash = @hash",
            new { hash },
            ct: ct
        );

    private static DateTimeOffset Utc(DateTime t) => new(DateTime.SpecifyKind(t, DateTimeKind.Utc));

    private static StoredImage? Usable(Row? row) =>
        row is { Bytes: { Length: > 0 } b, ContentType: { } type, FetchedUtc: { } at } ? new StoredImage(b, type, Utc(at)) : null;

    private static bool Due(StoredImage img, SiteSettings s, DateTimeOffset now) =>
        s.ImageRefreshDays > 0 && now - img.FetchedUtc > TimeSpan.FromDays(s.ImageRefreshDays);

    /// <summary>True when the owner allows fetching images from this host (the exact name or a subdomain of it).</summary>
    public static bool HostAllowed(Uri uri, IReadOnlyList<string> hosts) =>
        hosts.Any(h =>
            !string.IsNullOrWhiteSpace(h)
            && (
                uri.Host.Equals(h.Trim(), StringComparison.OrdinalIgnoreCase)
                || uri.Host.EndsWith("." + h.Trim(), StringComparison.OrdinalIgnoreCase)
            )
        );

    private async Task<(byte[] Bytes, string ContentType)?> FetchAsync(string source, SiteSettings s, CancellationToken ct)
    {
        if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || !HostAllowed(uri, s.ImageSourceHosts))
            return null;
        var max = Math.Max(1, s.ImageMaxKilobytes) * 1024L;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            using var req = new HttpRequestMessage(HttpMethod.Get, uri);
            using var resp = await http.CreateClient(ClientName)
                .SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token)
                .ConfigureAwait(false);
            var type = resp.Content.Headers.ContentType?.MediaType;
            // Raster images only: SVG can carry script.
            if (
                !resp.IsSuccessStatusCode
                || type is null
                || !type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                || type.Contains("svg", StringComparison.OrdinalIgnoreCase)
            )
                return null;
            if (resp.Content.Headers.ContentLength > max)
                return null;
            await using var stream = await resp.Content.ReadAsStreamAsync(cts.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var chunk = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(chunk, cts.Token).ConfigureAwait(false)) > 0)
            {
                buffer.Write(chunk, 0, read);
                if (buffer.Length > max)
                    return null;
            }

            return buffer.Length == 0 ? null : (buffer.ToArray(), type.ToLowerInvariant());
        }
        catch (Exception ex)
            when (ex is HttpRequestException or IOException || ex is OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger?.LogInformation(ex, "Fetching image {Hash} failed", Hash(source));
            return null;
        }
    }

    /// <summary>How many image links are known, how many are stored, and their total size, for the admin page.</summary>
    public async Task<ImageStats> StatsAsync(CancellationToken ct = default)
    {
        var row = await db.QuerySingleOrDefaultAsync<StatsRow>(
            "SELECT COUNT(*) AS Links, COALESCE(SUM(bytes IS NOT NULL), 0) AS StoredCount, COALESCE(SUM(size_bytes), 0) AS Bytes FROM images",
            null,
            ct: ct
        );
        return row is null ? new ImageStats(0, 0, 0) : new ImageStats(row.Links, (long)row.StoredCount, (long)row.Bytes);
    }

    private sealed class StatsRow
    {
        public long Links { get; set; }
        public decimal StoredCount { get; set; }
        public decimal Bytes { get; set; }
    }

    /// <summary>Drops every stored image's bytes; each is fetched again the next time it is viewed.</summary>
    public Task<int> ClearAsync(CancellationToken ct = default) =>
        db.ExecuteAsync(
            "UPDATE images SET bytes = NULL, size_bytes = 0, content_type = NULL, fetched_utc = NULL, failed_utc = NULL",
            null,
            ct
        );
}

public sealed record ImageStats(long Links, long Stored, long Bytes);
