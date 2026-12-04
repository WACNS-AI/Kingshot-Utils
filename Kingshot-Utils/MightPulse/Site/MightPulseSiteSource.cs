using System.Globalization;
using System.Text;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.GiftCodes.Sources;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.MightPulse.Site;

/// <summary>What one attempt to read the website came to; also the <c>error</c> column of its API call log row.</summary>
public static class SiteOutcome
{
    public const string Ok = "site";

    /// <summary>Switched off, kind not enabled, or nothing the website can answer: no request, nothing logged.</summary>
    public const string Skipped = "site_skipped";

    /// <summary>The website's search does not know this governor id yet.</summary>
    public const string NotIndexed = "site_not_indexed";

    public const string Robots = "site_robots";
    public const string Unreadable = "site_unreadable";
    public const string Timeout = "site_timeout";
    public const string Network = "site_network";

    /// <summary>Its turn under the per-minute limit was further off than <see cref="SiteSettings.SiteSourceMaxWaitSeconds"/>.</summary>
    public const string Busy = "site_busy";

    public static string Http(int status) => "site_http_" + status.ToString(CultureInfo.InvariantCulture);

    /// <summary>Every website row in the API call log has an error starting with this (none of the API's codes do).</summary>
    public const string LogPrefix = "site";

    /// <summary>The outcomes the website log page offers as a filter (HTTP failures are filtered by status code).</summary>
    public static readonly IReadOnlyList<string> Listed = [Ok, NotIndexed, Unreadable, Robots, Busy, Timeout, Network];
}

/// <summary>One website read: the mapped answer when <see cref="Outcome"/> is <see cref="SiteOutcome.Ok"/>.</summary>
public sealed record SiteFetch<T>(string Outcome, T? Value = default, DateTimeOffset? DataTime = null)
{
    public bool IsOk => Outcome == SiteOutcome.Ok && Value is not null;
}

/// <summary>Reads MightPulse's public website for a resource before an API call is spent.</summary>
public interface IMightPulseSiteSource
{
    /// <summary>Never throws for the website's failures (only for cancellation); the outcome says what happened.</summary>
    Task<SiteFetch<T>> TryGetAsync<T>(MightPulseResource resource, CancellationToken ct);
}

/// <summary>
/// The JSON MightPulse's own pages load from <c>mightpulse.com/api</c> (learned from its public script on 2026-11-16):
/// <list type="bullet">
/// <item>a player by governor id: <c>/api/search?q=</c> finds the site's uid, then <c>/api/players/{uid}</c>;</item>
/// <item>an alliance: <c>/api/alliances/lookup?kid=&amp;slug={tag}</c>;</item>
/// <item>KvK scores: <c>/api/kvk/scores/{kid}</c>.</item>
/// </list>
/// Kingdoms are not read: the website's kingdom answer has 2 of the 26 boards the stored copy keeps. Requests are spaced
/// to <see cref="SiteSettings.SiteSourcePerMinute"/> for the whole site (a read that would queue too long is "busy"), robots.txt is obeyed (read at most hourly), and
/// the source is never paused: a refusal is reported for that call only, and the next call tries again. Every request,
/// and every read held back by robots.txt or the pacer, goes to the <see cref="SiteRequestLog"/>.
/// </summary>
public sealed class MightPulseSiteSource(
    IHttpClientFactory http,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<MightPulseSiteSource>? logger = null,
    SiteRequestLog? requestLog = null
) : IMightPulseSiteSource
{
    public const string ClientName = "mightpulse-site";
    public const string UserAgent = "KingshotUtils/1.0 (alliance gift-code helper)";
    public const string KindPlayer = "player";
    public const string KindAlliance = "alliance";
    public const string KindKvkScores = "kvk_scores";
    public static readonly IReadOnlyList<string> AllKinds = [KindPlayer, KindAlliance, KindKvkScores];
    private const string RobotsToken = "KingshotUtils";
    private static readonly TimeSpan RobotsTtl = TimeSpan.FromHours(1);

    private readonly SemaphoreSlim _paceGate = new(1, 1);
    private DateTimeOffset _nextTurn = DateTimeOffset.MinValue;
    private readonly SemaphoreSlim _robotsGate = new(1, 1);
    private (string Base, DateTimeOffset At, RobotsRules Rules)? _robots;

    /// <summary>One read of one resource: what every request it makes is logged under.</summary>
    private sealed record Read(string BaseUrl, string ResourceKey, SiteSettings Settings);

    /// <summary>One GET: Body is null when it failed (the outcome says why); Entry is its log record, null when not logging.</summary>
    private sealed record Page(string Outcome, string? Body, SiteRequest? Entry);

    public async Task<SiteFetch<T>> TryGetAsync<T>(MightPulseResource resource, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var kind = KindOf(resource, typeof(T));
        if (!s.SiteSourceEnabled || kind is null || !s.SiteSourceKinds.Contains(kind, StringComparer.OrdinalIgnoreCase))
            return new SiteFetch<T>(SiteOutcome.Skipped);
        var baseUrl = s.SiteSourceBaseUrl.TrimEnd('/');
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out _))
            return new SiteFetch<T>(SiteOutcome.Skipped);

        var read = new Read(baseUrl, resource.Key, s);
        var fetched = resource switch
        {
            PlayerResource p => await PlayerAsync(p, read, ct).ConfigureAwait(false),
            AllianceResource a => await ReadAsync(
                    read,
                    "/api/alliances/lookup?kid=" + a.Kid.ToString(CultureInfo.InvariantCulture) + "&slug=" + Uri.EscapeDataString(a.Tag),
                    j => (SiteMapper.Alliance(j), SiteMapper.AllianceDataTime(j)),
                    ct
                )
                .ConfigureAwait(false),
            KvkScoresResource k => await ReadAsync(
                    read,
                    "/api/kvk/scores/" + k.Kid.ToString(CultureInfo.InvariantCulture),
                    j => SiteMapper.KvkScores(j) is { } v ? ((object?)v, v.UpdatedAt) : (null, null),
                    ct
                )
                .ConfigureAwait(false),
            _ => new SiteFetch<object>(SiteOutcome.Skipped),
        };

        if (fetched.Outcome != SiteOutcome.Ok && fetched.Outcome != SiteOutcome.Skipped && fetched.Outcome != SiteOutcome.NotIndexed)
            logger?.LogWarning("MightPulse website read for {Resource} failed: {Outcome}", resource.Key, fetched.Outcome);
        return fetched.IsOk && fetched.Value is T value
            ? new SiteFetch<T>(SiteOutcome.Ok, value, fetched.DataTime)
            : new SiteFetch<T>(fetched.IsOk ? SiteOutcome.Unreadable : fetched.Outcome);
    }

    /// <summary>The setting name for what <paramref name="resource"/> asks for, or null when the website cannot answer it.</summary>
    public static string? KindOf(MightPulseResource resource, Type answer) =>
        resource switch
        {
            PlayerResource when answer == typeof(PlayerDto) => KindPlayer,
            AllianceResource when answer == typeof(AllianceDto) => KindAlliance,
            KvkScoresResource when answer == typeof(KvkScoresDto) => KindKvkScores,
            _ => null,
        };

    private async Task<SiteFetch<object>> PlayerAsync(PlayerResource p, Read read, CancellationToken ct)
    {
        var uid = p.Id;
        if (p.IdType == PlayerIdType.GovernorId)
        {
            var search = await GetAsync(
                    read,
                    "/api/search?q=" + Uri.EscapeDataString(p.Id) + "&limit=10&live=0",
                    SiteRequestStep.Search,
                    ct
                )
                .ConfigureAwait(false);
            if (search.Body is null)
                return Done(search, search.Outcome);
            if (SiteMapper.SearchUid(search.Body, p.Id) is not { } found)
                return Done(search, search.Body.TrimStart().StartsWith('{') ? SiteOutcome.NotIndexed : SiteOutcome.Unreadable);
            Done(search, SiteOutcome.Ok);
            uid = found.ToString(CultureInfo.InvariantCulture);
        }

        return await ReadAsync(
                read,
                "/api/players/" + Uri.EscapeDataString(uid),
                j => (SiteMapper.Player(j), SiteMapper.PlayerDataTime(j)),
                ct
            )
            .ConfigureAwait(false);
    }

    private async Task<SiteFetch<object>> ReadAsync(
        Read read,
        string pathAndQuery,
        Func<string, (object? Value, DateTimeOffset? DataTime)> map,
        CancellationToken ct
    )
    {
        var page = await GetAsync(read, pathAndQuery, SiteRequestStep.Read, ct).ConfigureAwait(false);
        if (page.Body is null)
            return Done(page, page.Outcome);
        var (value, dataTime) = map(page.Body);
        if (value is null)
            return Done(page, SiteOutcome.Unreadable);
        Done(page, SiteOutcome.Ok);
        return new SiteFetch<object>(SiteOutcome.Ok, value, dataTime);
    }

    /// <summary>Logs the request with its final outcome (a 200 can still be unreadable) and returns that outcome as a fetch.</summary>
    private SiteFetch<object> Done(Page page, string outcome)
    {
        if (page.Entry is { } e)
            requestLog?.Record(e with { Outcome = outcome });
        return new SiteFetch<object>(outcome);
    }

    /// <summary>One paced GET. Body is null when it failed; the outcome says why.</summary>
    private async Task<Page> GetAsync(Read read, string pathAndQuery, string step, CancellationToken ct)
    {
        var s = read.Settings;
        var url = read.BaseUrl + pathAndQuery;
        var logging = requestLog is not null && s.SiteRequestLogEnabled;

        if (s.SiteSourceRespectRobots && !(await RobotsAsync(read, ct).ConfigureAwait(false)).IsAllowed(pathAndQuery))
            return new Page(
                SiteOutcome.Robots,
                null,
                logging ? NewEntry(read, step, url) with { Reason = "robots.txt does not allow this address for " + RobotsToken } : null
            );

        var (turn, wait) = await TakeTurnAsync(s, ct).ConfigureAwait(false);
        if (!turn)
            return new Page(
                SiteOutcome.Busy,
                null,
                logging
                    ? NewEntry(read, step, url) with
                    {
                        Reason = string.Create(
                            CultureInfo.InvariantCulture,
                            $"next turn was {wait.TotalSeconds:0.#} s away; a read waits at most {Math.Clamp(s.SiteSourceMaxWaitSeconds, 0, 300)} s"
                        ),
                        WaitMs = Ms(wait),
                    }
                    : null
            );

        var entry = logging ? NewEntry(read, step, url) with { WaitMs = Ms(wait) } : null;
        var timeout = Math.Clamp(s.SiteSourceTimeoutSeconds, 1, 120);
        // A visitor's fetch has one deadline for the whole fetch: this request gets no more than what is left of it.
        var left = LiveDeadline.Remaining(time);
        var capped = left is { } span && span < TimeSpan.FromSeconds(timeout);
        using var deadline = capped ? new CancellationTokenSource(left!.Value, time) : null;
        var allowed = capped ? Math.Round(left!.Value.TotalSeconds, 1) : timeout;
        using var cts = deadline is null
            ? CancellationTokenSource.CreateLinkedTokenSource(ct)
            : CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        cts.CancelAfter(TimeSpan.FromSeconds(timeout));
        var started = time.GetTimestamp();
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var response = await http.CreateClient(ClientName).SendAsync(request, cts.Token).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return response.IsSuccessStatusCode
                ? new Page(SiteOutcome.Ok, body, Answered(entry, response, body, s, started))
                : new Page(SiteOutcome.Http((int)response.StatusCode), null, Answered(entry, response, body, s, started));
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            return new Page(
                SiteOutcome.Timeout,
                null,
                Failed(entry, ex, started, string.Create(CultureInfo.InvariantCulture, $"no answer within {allowed} s"))
            );
        }
        catch (HttpRequestException ex)
        {
            return new Page(SiteOutcome.Network, null, Failed(entry, ex, started, ex.HttpRequestError.ToString()));
        }
    }

    /// <summary>A log record for a request about to be sent (or held back); the caller fills in how it went.</summary>
    private SiteRequest NewEntry(Read read, string step, string url) =>
        new(
            Id: 0,
            Utc: time.GetUtcNow().UtcDateTime,
            Source: ApiCallSource.Now,
            ResourceKey: read.ResourceKey,
            Step: step,
            Method: "GET",
            Url: url,
            UserAgent: UserAgent,
            Outcome: SiteOutcome.Ok,
            StatusCode: null,
            Reason: null,
            Error: null,
            WaitMs: 0,
            DurationMs: 0,
            ResponseBytes: null,
            ContentType: null,
            ResponseHeaders: null,
            BodySample: null,
            TraceId: TraceRef.Ambient()
        );

    private SiteRequest? Answered(SiteRequest? entry, HttpResponseMessage response, string body, SiteSettings s, long started)
    {
        if (entry is null)
            return null;
        var keep = Math.Clamp(s.SiteRequestLogBodyChars, 0, SiteRequestLog.MaxBodyChars);
        var status = (int)response.StatusCode;
        return entry with
        {
            Outcome = response.IsSuccessStatusCode ? SiteOutcome.Ok : SiteOutcome.Http(status),
            StatusCode = status,
            Reason = response.ReasonPhrase,
            DurationMs = Ms(time.GetElapsedTime(started)),
            ResponseBytes = response.Content.Headers.ContentLength is { } n
                ? (int)Math.Min(n, int.MaxValue)
                : Encoding.UTF8.GetByteCount(body),
            ContentType = response.Content.Headers.ContentType?.ToString(),
            ResponseHeaders = SiteRequestLog.FormatHeaders(response),
            BodySample =
                keep == 0 || body.Length == 0 ? null
                : body.Length <= keep ? body
                : body[..keep],
        };
    }

    private SiteRequest? Failed(SiteRequest? entry, Exception ex, long started, string reason) =>
        entry is null
            ? null
            : entry with
            {
                Outcome = ex is HttpRequestException ? SiteOutcome.Network : SiteOutcome.Timeout,
                Reason = reason,
                Error = ex.GetType().Name + ": " + ex.Message + (ex.InnerException is { } inner ? " → " + inner.Message : ""),
                DurationMs = Ms(time.GetElapsedTime(started)),
            };

    private static int Ms(TimeSpan t) => (int)Math.Clamp(t.TotalMilliseconds, 0, int.MaxValue);

    /// <summary>
    /// Reserves the next free slot under <see cref="SiteSettings.SiteSourcePerMinute"/> (shared by the whole site) and waits
    /// for it; false, with nothing reserved, when that slot is more than <see cref="SiteSettings.SiteSourceMaxWaitSeconds"/>
    /// away, so a visitor's page goes to the API instead of queueing behind a burst. Wait is how far off the slot was.
    /// </summary>
    private async Task<(bool Ok, TimeSpan Wait)> TakeTurnAsync(SiteSettings s, CancellationToken ct)
    {
        TimeSpan wait;
        await _paceGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            var start = _nextTurn > now ? _nextTurn : now;
            wait = start - now;
            var limit = TimeSpan.FromSeconds(Math.Clamp(s.SiteSourceMaxWaitSeconds, 0, 300));
            if (LiveDeadline.Remaining(time) is { } left && left < limit)
                limit = left; // a visitor's fetch cannot wait past its deadline
            if (wait > limit)
                return (false, wait);
            _nextTurn = start + TimeSpan.FromSeconds(60.0 / Math.Clamp(s.SiteSourcePerMinute, 1, 60));
        }
        finally
        {
            _paceGate.Release();
        }

        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, time, ct).ConfigureAwait(false);
        return (true, wait);
    }

    private async Task<RobotsRules> RobotsAsync(Read read, CancellationToken ct)
    {
        var (baseUrl, s) = (read.BaseUrl, read.Settings);
        await _robotsGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            if (_robots is { } cached && cached.Base == baseUrl && now - cached.At < RobotsTtl)
                return cached.Rules;

            var rules = RobotsRules.AllowAll;
            var url = baseUrl + "/robots.txt";
            var entry = requestLog is not null && s.SiteRequestLogEnabled ? NewEntry(read, SiteRequestStep.Robots, url) : null;
            var started = time.GetTimestamp();
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(s.SiteSourceTimeoutSeconds, 1, 120)));
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                using var response = await http.CreateClient(ClientName).SendAsync(request, cts.Token).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    rules = RobotsRules.Parse(body, RobotsToken);
                entry = Answered(entry, response, body, s, started);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                logger?.LogInformation(ex, "MightPulse website robots.txt could not be read; treating it as allowing everything");
                entry = Failed(entry, ex, started, "robots.txt could not be read; treated as allowing everything");
            }

            if (entry is not null)
                requestLog?.Record(entry);
            _robots = (baseUrl, now, rules);
            return rules;
        }
        finally
        {
            _robotsGate.Release();
        }
    }
}
