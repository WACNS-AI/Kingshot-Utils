using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.GiftCodes.Sources;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes;

/// <summary>
/// What one source did in one run. <see cref="Outcome"/>: ok, failed, unavailable, skipped. <see cref="Note"/>: something
/// the owner should see about how it was fetched (<see cref="GiftCodeCheckService.NoteRobotsPermission"/>), or null.
/// </summary>
public sealed record RunSourceDetail(long SourceId, string Name, string Outcome, int Found, int New, string? Error, string? Note = null);

public sealed record GiftCodeRun(
    long Id,
    string Trigger,
    DateTime StartedUtc,
    DateTime? FinishedUtc,
    int SourcesChecked,
    int SourcesFailed,
    int SourcesSkipped,
    int NewCodes,
    int DuplicateCodes,
    int ExpiredCodes,
    IReadOnlyList<RunSourceDetail> Details
);

/// <summary>
/// One check of every enabled source: fetch, parse, record each code (publishing when the source is trusted or the owner
/// publishes everything), expire codes past their date, and log the run. A source that blocks automated fetching is marked
/// unavailable and left alone until <see cref="SiteSettings.GiftCodeUnavailableRetryHours"/> pass or the owner retries it.
/// </summary>
public sealed class GiftCodeCheckService(
    GiftCodeSourceStore sources,
    GiftCodeStore codes,
    GiftCodeParsers parsers,
    GiftCodeFetcher fetcher,
    ISiteSettingsService settings,
    IMySqlDb db,
    TimeProvider time,
    ILogger<GiftCodeCheckService>? logger = null
)
{
    public const string TriggerSchedule = "schedule";
    public const string TriggerManual = "manual";

    /// <summary>The run-log note for a source fetched without reading robots.txt, by the owner's recorded permission.</summary>
    public const string NoteRobotsPermission = "robots-permission";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _gate = new(1, 1);

    public async Task<GiftCodeRun> RunAsync(string trigger, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await RunLockedAsync(trigger, ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<GiftCodeRun> RunLockedAsync(string trigger, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var started = time.GetUtcNow().UtcDateTime;
        var runId = await db.ExecuteScalarAsync<long>(
                "INSERT INTO gift_code_runs (trigger_kind, started_utc) VALUES (@trigger, @started); SELECT LAST_INSERT_ID();",
                new { trigger, started },
                ct
            )
            .ConfigureAwait(false);

        var details = new List<RunSourceDetail>();
        int newCodes = 0,
            duplicates = 0;
        var retryAfter = TimeSpan.FromHours(Math.Clamp(s.GiftCodeUnavailableRetryHours, 1, 720));
        var timeout = TimeSpan.FromSeconds(Math.Clamp(s.GiftCodeFetchTimeoutSeconds, 5, 120));

        foreach (var source in await sources.AllAsync(ct).ConfigureAwait(false))
        {
            if (!source.Enabled)
                continue;
            if (source.State == SourceState.Unavailable && source.LastCheckedUtc is { } last && started - last < retryAfter)
            {
                details.Add(new RunSourceDetail(source.Id, source.Name, "skipped", 0, 0, source.LastError));
                continue;
            }

            var detail = await CheckOneAsync(source, s, timeout, ct).ConfigureAwait(false);
            details.Add(detail.Detail);
            newCodes += detail.Detail.New;
            duplicates += detail.Duplicates;
        }

        var expired = await codes.ExpireDueAsync(ct).ConfigureAwait(false);
        var run = new GiftCodeRun(
            runId,
            trigger,
            started,
            time.GetUtcNow().UtcDateTime,
            details.Count(d => d.Outcome != "skipped"),
            details.Count(d => d.Outcome is "failed" or "unavailable"),
            details.Count(d => d.Outcome == "skipped"),
            newCodes,
            duplicates,
            expired,
            details
        );
        await db.ExecuteAsync(
                """
                UPDATE gift_code_runs SET finished_utc = @FinishedUtc, sources_checked = @SourcesChecked, sources_failed = @SourcesFailed,
                    sources_skipped = @SourcesSkipped, new_codes = @NewCodes, duplicate_codes = @DuplicateCodes,
                    expired_codes = @ExpiredCodes, details = @details
                WHERE id = @Id
                """,
                new
                {
                    run.FinishedUtc,
                    run.SourcesChecked,
                    run.SourcesFailed,
                    run.SourcesSkipped,
                    run.NewCodes,
                    run.DuplicateCodes,
                    run.ExpiredCodes,
                    details = JsonSerializer.Serialize(details, Json),
                    run.Id,
                },
                ct
            )
            .ConfigureAwait(false);
        if (run.NewCodes > 0 || run.SourcesFailed > 0)
            logger?.LogInformation(
                "Gift-code check: {New} new, {Duplicates} known, {Failed} of {Checked} sources failed",
                run.NewCodes,
                run.DuplicateCodes,
                run.SourcesFailed,
                run.SourcesChecked
            );
        return run;
    }

    private async Task<(RunSourceDetail Detail, int Duplicates)> CheckOneAsync(
        GiftCodeSource source,
        SiteSettings s,
        TimeSpan timeout,
        CancellationToken ct
    )
    {
        string? note = null;
        RunSourceDetail Fail(string outcome, string error) => new(source.Id, source.Name, outcome, 0, 0, error, note);

        var parser = parsers.Find(source.Kind);
        if (parser is null)
        {
            await sources.RecordAsync(source.Id, SourceState.Failed, null, "Unknown parser: " + source.Kind, ct).ConfigureAwait(false);
            return (Fail("failed", "Unknown parser: " + source.Kind), 0);
        }

        FetchResult fetched;
        try
        {
            fetched = await fetcher.FetchAsync(source.Url, timeout, source.RobotsPermission, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger?.LogWarning(ex, "Fetching gift-code source {Source} failed", source.Name);
            fetched = new FetchResult(FetchOutcome.Failed, null, null, "Unexpected error");
        }

        if (fetched.RobotsSkipped)
        {
            note = NoteRobotsPermission;
            logger?.LogInformation("Gift-code source {Source}: robots.txt skipped by the owner's recorded permission", source.Name);
        }

        if (fetched.Outcome != FetchOutcome.Ok)
        {
            var state = fetched.Outcome == FetchOutcome.Unavailable ? SourceState.Unavailable : SourceState.Failed;
            await sources.RecordAsync(source.Id, state, null, fetched.Error, ct).ConfigureAwait(false);
            return (Fail(state == SourceState.Unavailable ? "unavailable" : "failed", fetched.Error ?? "Failed"), 0);
        }

        IReadOnlyList<FoundCode> found;
        try
        {
            found = parser.Parse(fetched.Body!, new SourceOptions(source.StartMarker, source.EndMarker), time.GetUtcNow());
        }
        catch (GiftCodeParseException ex)
        {
            // The body is not the shape the parser reads: a failure in the log, retried next run (never held back).
            logger?.LogWarning("Gift-code source {Source} answered in an unexpected format: {Reason}", source.Name, ex.Message);
            var error = "Unexpected format: " + ex.Message;
            await sources.RecordAsync(source.Id, SourceState.Failed, 0, error, ct).ConfigureAwait(false);
            return (Fail("failed", error), 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Parsing gift-code source {Source} failed", source.Name);
            found = [];
        }

        // A page that yields nothing most likely changed its layout: say so rather than report "ok, 0 codes".
        if (found.Count == 0)
        {
            await sources.RecordAsync(source.Id, SourceState.Failed, 0, "No codes found on the page", ct).ConfigureAwait(false);
            return (Fail("failed", "No codes found on the page"), 0);
        }

        int added = 0,
            duplicates = 0;
        var publish = source.Trusted || s.GiftCodeAutoPublishAll;
        foreach (var code in found)
        {
            switch (await codes.RecordFoundAsync(code.Code, code.ExpiresUtc, source.Name, source.Id, publish, ct).ConfigureAwait(false))
            {
                case SourceSighting.New:
                    added++;
                    break;
                case SourceSighting.Duplicate:
                    duplicates++;
                    break;
            }
        }

        await sources.RecordAsync(source.Id, SourceState.Ok, found.Count, null, ct).ConfigureAwait(false);
        return (new RunSourceDetail(source.Id, source.Name, "ok", found.Count, added, null, note), duplicates);
    }

    private sealed class RunRow
    {
        public long Id { get; set; }
        public string TriggerKind { get; set; } = "";
        public DateTime StartedUtc { get; set; }
        public DateTime? FinishedUtc { get; set; }
        public int SourcesChecked { get; set; }
        public int SourcesFailed { get; set; }
        public int SourcesSkipped { get; set; }
        public int NewCodes { get; set; }
        public int DuplicateCodes { get; set; }
        public int ExpiredCodes { get; set; }
        public string? Details { get; set; }
    }

    /// <summary>The latest runs, newest first.</summary>
    public async Task<IReadOnlyList<GiftCodeRun>> RecentRunsAsync(int limit, CancellationToken ct = default)
    {
        var rows = await db.QueryAsync<RunRow>(
                "SELECT id AS Id, trigger_kind AS TriggerKind, started_utc AS StartedUtc, finished_utc AS FinishedUtc, "
                    + "sources_checked AS SourcesChecked, sources_failed AS SourcesFailed, sources_skipped AS SourcesSkipped, "
                    + "new_codes AS NewCodes, duplicate_codes AS DuplicateCodes, expired_codes AS ExpiredCodes, details AS Details "
                    + "FROM gift_code_runs ORDER BY started_utc DESC, id DESC LIMIT @limit",
                new { limit },
                ct: ct
            )
            .ConfigureAwait(false);
        return rows.Select(r => new GiftCodeRun(
                r.Id,
                r.TriggerKind,
                DateTime.SpecifyKind(r.StartedUtc, DateTimeKind.Utc),
                r.FinishedUtc is { } f ? DateTime.SpecifyKind(f, DateTimeKind.Utc) : null,
                r.SourcesChecked,
                r.SourcesFailed,
                r.SourcesSkipped,
                r.NewCodes,
                r.DuplicateCodes,
                r.ExpiredCodes,
                r.Details is null ? [] : JsonSerializer.Deserialize<List<RunSourceDetail>>(r.Details, Json) ?? []
            ))
            .ToList();
    }

    /// <summary>When the latest run started, or null when none has.</summary>
    public async Task<DateTime?> LastStartedAsync(CancellationToken ct = default) =>
        await db.ExecuteScalarAsync<DateTime?>("SELECT MAX(started_utc) FROM gift_code_runs", ct: ct).ConfigureAwait(false) is { } d
            ? DateTime.SpecifyKind(d, DateTimeKind.Utc)
            : null;
}
