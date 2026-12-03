using System.Text;
using System.Threading.Channels;
using Dapper;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Site;

/// <summary>What a website request was for.</summary>
public static class SiteRequestStep
{
    public const string Robots = "robots";
    public const string Search = "search";
    public const string Read = "read";
}

/// <summary>
/// One website request, or one read that was not sent (<see cref="SiteOutcome.Robots"/>, <see cref="SiteOutcome.Busy"/>:
/// no status code, no duration). <see cref="Outcome"/> is the final word on the request, so a 200 whose JSON could not be
/// used says <see cref="SiteOutcome.Unreadable"/> or <see cref="SiteOutcome.NotIndexed"/>.
/// </summary>
public sealed record SiteRequest(
    long Id,
    DateTime Utc,
    string Source,
    string ResourceKey,
    string Step,
    string Method,
    string Url,
    string UserAgent,
    string Outcome,
    int? StatusCode,
    string? Reason,
    string? Error,
    int WaitMs,
    int DurationMs,
    int? ResponseBytes,
    string? ContentType,
    string? ResponseHeaders,
    string? BodySample,
    string? TraceId
)
{
    public bool IsOk => Outcome == SiteOutcome.Ok;
}

/// <summary>The filters of the website log page; null or empty means any.</summary>
public sealed record SiteRequestFilter(
    string? Outcome = null,
    int? StatusCode = null,
    string? Step = null,
    string? Source = null,
    string? Text = null,
    string? TraceIdPrefix = null,
    bool FailuresOnly = false
);

/// <summary>A count per outcome over a time window, for the summary line of the website log page.</summary>
public sealed record SiteOutcomeCount(string Outcome, long Requests);

/// <summary>
/// The website request log (<c>site_requests</c>): written through a bounded queue in batches (a request never waits on
/// the database), pruned hourly to <see cref="SiteSettings.SiteRequestLogRetentionDays"/>, read by Admin → Website log.
/// </summary>
public sealed class SiteRequestLog(IMySqlDb db, ISiteSettingsService settings, TimeProvider time, ILogger<SiteRequestLog>? logger = null)
    : BackgroundService
{
    public const int PageSize = 100;
    public const int MaxBodyChars = 100_000;
    private const int MaxHeaderChars = 4000;
    private static readonly TimeSpan FlushEvery = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    private readonly Channel<SiteRequest> _queue = Channel.CreateBounded<SiteRequest>(
        new BoundedChannelOptions(5_000) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = true }
    );

    private readonly SemaphoreSlim _flushGate = new(1, 1);
    private DateTime _lastPrune = DateTime.MinValue;

    public void Record(SiteRequest request) => _queue.Writer.TryWrite(request);

    /// <summary>Response headers as "Name: value" lines, cookies left out, at most a few thousand characters.</summary>
    public static string? FormatHeaders(HttpResponseMessage response)
    {
        var sb = new StringBuilder();
        foreach (var (name, values) in response.Headers.Concat(response.Content.Headers))
        {
            if (name.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                continue;
            sb.Append(name).Append(": ").AppendJoin(", ", values).Append('\n');
        }

        return sb.Length == 0 ? null : Cut(sb.ToString().TrimEnd('\n'), MaxHeaderChars);
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => WriteLoopAsync(stoppingToken));

    private async Task WriteLoopAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(FlushEvery, time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await FlushAsync(stoppingToken).ConfigureAwait(false);
                    await PruneIfDueAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger?.LogWarning(ex, "The website request log write failed; it will run again at the next tick");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        await FlushAsync(CancellationToken.None).ConfigureAwait(false);
    }

    public async Task FlushAsync(CancellationToken ct = default)
    {
        await _flushGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var batch = new List<SiteRequest>();
            while (_queue.Reader.TryRead(out var r))
            {
                batch.Add(r);
                if (batch.Count == 100)
                {
                    await InsertAsync(batch).ConfigureAwait(false);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
                await InsertAsync(batch).ConfigureAwait(false);
        }
        finally
        {
            _flushGate.Release();
        }
    }

    private async Task InsertAsync(List<SiteRequest> batch)
    {
        try
        {
            var sql = new StringBuilder(
                "INSERT INTO site_requests (utc, source, resource_key, step, method, url, user_agent, outcome, status_code, reason, "
                    + "error, wait_ms, duration_ms, response_bytes, content_type, response_headers, body_sample, trace_id) VALUES "
            );
            var args = new DynamicParameters();
            for (var i = 0; i < batch.Count; i++)
            {
                var r = batch[i];
                if (i > 0)
                    sql.Append(',');
                sql.Append(
                    $"(@u{i},@s{i},@k{i},@st{i},@m{i},@url{i},@ua{i},@o{i},@sc{i},@re{i},@e{i},@w{i},@d{i},@b{i},@ct{i},@h{i},@bs{i},@t{i})"
                );
                args.Add($"u{i}", r.Utc);
                args.Add($"s{i}", Cut(r.Source, 20));
                args.Add($"k{i}", Cut(r.ResourceKey, 760));
                args.Add($"st{i}", Cut(r.Step, 20));
                args.Add($"m{i}", Cut(r.Method, 10));
                args.Add($"url{i}", Cut(r.Url, 2048));
                args.Add($"ua{i}", Cut(r.UserAgent, 300));
                args.Add($"o{i}", Cut(r.Outcome, 40));
                args.Add($"sc{i}", r.StatusCode);
                args.Add($"re{i}", CutOrNull(r.Reason, 200));
                args.Add($"e{i}", CutOrNull(r.Error, 1000));
                args.Add($"w{i}", r.WaitMs);
                args.Add($"d{i}", r.DurationMs);
                args.Add($"b{i}", r.ResponseBytes);
                args.Add($"ct{i}", CutOrNull(r.ContentType, 200));
                args.Add($"h{i}", CutOrNull(r.ResponseHeaders, MaxHeaderChars));
                args.Add($"bs{i}", CutOrNull(r.BodySample, MaxBodyChars));
                args.Add($"t{i}", CutOrNull(r.TraceId, 32));
            }

            await db.ExecuteAsync(sql.ToString(), args, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Saving {Count} website request records failed; they are dropped", batch.Count);
        }
    }

    private async Task PruneIfDueAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (now - _lastPrune < PruneEvery)
            return;
        _lastPrune = now;
        try
        {
            var days = (await settings.GetAsync(ct).ConfigureAwait(false)).SiteRequestLogRetentionDays;
            if (days <= 0)
                return;
            while (
                await db.ExecuteAsync("DELETE FROM site_requests WHERE utc < @cutoff LIMIT 5000", new { cutoff = now.AddDays(-days) }, ct)
                    .ConfigureAwait(false) == 5000
            ) { }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Pruning the website request log failed");
        }
    }

    private const string Columns =
        "id AS Id, utc AS Utc, source AS Source, resource_key AS ResourceKey, step AS Step, method AS Method, url AS Url, "
        + "user_agent AS UserAgent, outcome AS Outcome, status_code AS StatusCode, reason AS Reason, error AS Error, "
        + "wait_ms AS WaitMs, duration_ms AS DurationMs, response_bytes AS ResponseBytes, content_type AS ContentType, "
        + "response_headers AS ResponseHeaders, body_sample AS BodySample, trace_id AS TraceId";

    // The list leaves the large columns out; the detail page reads them.
    private const string ListColumns =
        "id AS Id, utc AS Utc, source AS Source, resource_key AS ResourceKey, step AS Step, method AS Method, url AS Url, "
        + "user_agent AS UserAgent, outcome AS Outcome, status_code AS StatusCode, reason AS Reason, error AS Error, "
        + "wait_ms AS WaitMs, duration_ms AS DurationMs, response_bytes AS ResponseBytes, content_type AS ContentType, "
        + "NULL AS ResponseHeaders, NULL AS BodySample, trace_id AS TraceId";

    /// <summary>Newest first, <see cref="PageSize"/> to a page.</summary>
    public async Task<(IReadOnlyList<SiteRequest> Rows, int Total)> SearchAsync(SiteRequestFilter f, int page, CancellationToken ct)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        var where = new List<string>();
        var args = new DynamicParameters();
        if (!string.IsNullOrWhiteSpace(f.Outcome))
        {
            where.Add("outcome = @outcome");
            args.Add("outcome", f.Outcome.Trim());
        }

        if (f.FailuresOnly)
        {
            where.Add("outcome <> @ok");
            args.Add("ok", SiteOutcome.Ok);
        }

        if (f.StatusCode is { } code)
        {
            where.Add("status_code = @code");
            args.Add("code", code);
        }

        if (!string.IsNullOrWhiteSpace(f.Step))
        {
            where.Add("step = @step");
            args.Add("step", f.Step.Trim());
        }

        if (!string.IsNullOrWhiteSpace(f.Source))
        {
            where.Add("source = @source");
            args.Add("source", f.Source.Trim());
        }

        if (!string.IsNullOrWhiteSpace(f.TraceIdPrefix))
        {
            where.Add($"trace_id LIKE @trace {SqlLike.EscapeClause}");
            args.Add("trace", SqlLike.Escape(f.TraceIdPrefix.Trim().ToLowerInvariant()) + "%");
        }

        if (!string.IsNullOrWhiteSpace(f.Text))
        {
            where.Add(
                $"(url LIKE @text {SqlLike.EscapeClause} OR resource_key LIKE @text {SqlLike.EscapeClause} "
                    + $"OR error LIKE @text {SqlLike.EscapeClause} OR reason LIKE @text {SqlLike.EscapeClause})"
            );
            args.Add("text", "%" + SqlLike.Escape(f.Text.Trim()) + "%");
        }

        page = Math.Max(1, page);
        args.Add("take", PageSize);
        args.Add("skip", (page - 1) * PageSize);
        var clause = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
        var total = await db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM site_requests{clause}", args, ct).ConfigureAwait(false);
        var rows = await db.QueryAsync<Row>(
                $"SELECT {ListColumns} FROM site_requests{clause} ORDER BY utc DESC, id DESC LIMIT @take OFFSET @skip",
                args,
                readOnly: true,
                ct: ct
            )
            .ConfigureAwait(false);
        return (rows.Select(r => r.ToEntry()).ToList(), (int)total);
    }

    public async Task<SiteRequest?> GetAsync(long id, CancellationToken ct)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        var row = await db.QuerySingleOrDefaultAsync<Row>($"SELECT {Columns} FROM site_requests WHERE id = @id", new { id }, ct: ct)
            .ConfigureAwait(false);
        return row?.ToEntry();
    }

    public async Task<IReadOnlyList<SiteRequest>> ForTraceAsync(string traceId, CancellationToken ct)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        return (
            await db.QueryAsync<Row>(
                    $"SELECT {ListColumns} FROM site_requests WHERE trace_id = @traceId ORDER BY utc, id",
                    new { traceId },
                    readOnly: true,
                    ct: ct
                )
                .ConfigureAwait(false)
        )
            .Select(r => r.ToEntry())
            .ToList();
    }

    /// <summary>Requests per outcome since <paramref name="fromUtc"/>, most first.</summary>
    public async Task<IReadOnlyList<SiteOutcomeCount>> OutcomesSinceAsync(DateTime fromUtc, CancellationToken ct)
    {
        await FlushAsync(ct).ConfigureAwait(false);
        return (
            await db.QueryAsync<CountRow>(
                    "SELECT outcome AS Outcome, COUNT(*) AS Requests FROM site_requests WHERE utc >= @fromUtc GROUP BY outcome ORDER BY Requests DESC",
                    new { fromUtc },
                    readOnly: true,
                    ct: ct
                )
                .ConfigureAwait(false)
        )
            .Select(c => new SiteOutcomeCount(c.Outcome, c.Requests))
            .ToList();
    }

    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max];

    private static string? CutOrNull(string? s, int max) => s is null ? null : Cut(s, max);

    private sealed class CountRow
    {
        public string Outcome { get; set; } = "";
        public long Requests { get; set; }
    }

    private sealed class Row
    {
        public long Id { get; set; }
        public DateTime Utc { get; set; }
        public string Source { get; set; } = "";
        public string ResourceKey { get; set; } = "";
        public string Step { get; set; } = "";
        public string Method { get; set; } = "";
        public string Url { get; set; } = "";
        public string UserAgent { get; set; } = "";
        public string Outcome { get; set; } = "";
        public int? StatusCode { get; set; }
        public string? Reason { get; set; }
        public string? Error { get; set; }
        public int WaitMs { get; set; }
        public int DurationMs { get; set; }
        public int? ResponseBytes { get; set; }
        public string? ContentType { get; set; }
        public string? ResponseHeaders { get; set; }
        public string? BodySample { get; set; }
        public string? TraceId { get; set; }

        public SiteRequest ToEntry() =>
            new(
                Id,
                DateTime.SpecifyKind(Utc, DateTimeKind.Utc),
                Source,
                ResourceKey,
                Step,
                Method,
                Url,
                UserAgent,
                Outcome,
                StatusCode,
                Reason,
                Error,
                WaitMs,
                DurationMs,
                ResponseBytes,
                ContentType,
                ResponseHeaders,
                BodySample,
                TraceId
            );
    }
}
