using System.Net.Http.Headers;
using System.Text.Json;
using Kingshot_Utils.MightPulse.Dtos;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Raw MightPulse API client: one HTTP call per method, no caching or queueing. Request headers (and so the
/// API key) are never logged.
/// </summary>
public sealed class MightPulseHttpClient : IMightPulseClient
{
    public const string UserAgent = "KingshotUtils/1.0 (+self-hosted)";
    public const int MaxBatchIds = 50;
    public const string ScoresUnavailable = "scores_unavailable";

    private readonly HttpClient _http;
    private readonly MightPulseOptions _options;
    private readonly string? _apiKey;
    private readonly int? _maxAgeSeconds;
    private readonly int? _waitSeconds;

    public event Action<RateLimitSnapshot>? RateLimitObserved;

    /// <param name="apiKey">The key to send, supplied per client (it is not read from the options).</param>
    /// <param name="maxAgeSeconds">For player and alliance data: the oldest MightPulse-side copy accepted (<c>max_age</c>, raised to the API minimum of 60). Null sends none.</param>
    /// <param name="waitSeconds">For player and alliance data: how long MightPulse may hold the call to finish an update it starts (<c>wait</c>, at most 60). Null or 0 sends none.</param>
    public MightPulseHttpClient(
        HttpClient http,
        IOptions<MightPulseOptions> options,
        string? apiKey,
        int? maxAgeSeconds = null,
        int? waitSeconds = null
    )
    {
        _http = http;
        _options = options.Value;
        _apiKey = apiKey;
        _maxAgeSeconds = maxAgeSeconds;
        _waitSeconds = waitSeconds;
    }

    /// <summary>The smallest <c>max_age</c> (seconds) MightPulse accepts; anything lower is rejected with a 422.</summary>
    public const int MinMaxAgeSeconds = 60;

    /// <summary>The longest <c>wait</c> (seconds) MightPulse accepts; anything higher is rejected with a 422.</summary>
    public const int MaxWaitSeconds = 60;

    /// <summary>Response header marking the free follow-up call after an update (it does not count against the limits).</summary>
    public const string FreeFollowupHeader = "X-Free-Followup";

    // Only player and alliance endpoints take max_age and wait.
    private string FreshQuery =>
        (_maxAgeSeconds is { } m ? $"&max_age={Inv(Math.Max(MinMaxAgeSeconds, m))}" : "")
        + (_waitSeconds is > 0 and var w ? $"&wait={Inv(Math.Min(MaxWaitSeconds, w))}" : "");

    private static string Inv(int v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

    public Task<MightPulseResult<PlayerDto>> GetPlayerAsync(
        string id,
        PlayerIncludes include = PlayerIncludes.Base,
        PlayerIdType idType = PlayerIdType.GovernorId,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        var path = $"/players/{Esc(id)}?include={include.ToQueryValue()}";
        if (idType != PlayerIdType.GovernorId)
            path += $"&id_type={idType.ToQueryValue()}";
        path += FreshQuery;
        return GetAsync<PlayerDto>(path, ct);
    }

    public Task<MightPulseResult<PlayersBatchDto>> GetPlayersAsync(
        IReadOnlyList<string> ids,
        PlayerIncludes include = PlayerIncludes.Base,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        if (ids.Count > MaxBatchIds)
            throw new ArgumentException($"At most {MaxBatchIds} ids per request.", nameof(ids));
        var joined = string.Join(',', ids.Select(Esc));
        return GetAsync<PlayersBatchDto>($"/players?ids={joined}&include={include.ToQueryValue()}{FreshQuery}", ct);
    }

    public Task<MightPulseResult<AllianceDto>> GetAllianceAsync(
        int kid,
        string tag,
        AllianceIncludes include = AllianceIncludes.Info | AllianceIncludes.Roster,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<AllianceDto>($"/alliances/{kid}/{Esc(tag)}?include={include.ToQueryValue()}{FreshQuery}", ct);

    public Task<MightPulseResult<AllianceMembersDto>> GetAllianceMembersAsync(
        int kid,
        string tag,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) =>
        GetAsync<AllianceMembersDto>(
            $"/alliances/{kid}/{Esc(tag)}?include={(AllianceIncludes.Info | AllianceIncludes.MembersFull).ToQueryValue()}{FreshQuery}",
            ct
        );

    public Task<MightPulseResult<KingdomPage>> GetKingdomsAsync(
        int page = 1,
        int size = 24,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<KingdomPage>($"/kingdoms?page={page}&size={size}", ct);

    public Task<MightPulseResult<KingdomDetailDto>> GetKingdomAsync(
        int kid,
        bool includeBoards = false,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<KingdomDetailDto>($"/kingdoms/{kid}" + (includeBoards ? "?include=boards" : ""), ct);

    public Task<MightPulseResult<RanksDto>> GetRanksAsync(
        int kid,
        string board,
        int limit = 100,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<RanksDto>($"/kingdoms/{kid}/ranks?board={Esc(board)}&limit={limit}", ct);

    public Task<MightPulseResult<KingdomEventsDto>> GetEventsAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<KingdomEventsDto>($"/kingdoms/{kid}/events", ct);

    public Task<MightPulseResult<KvkDto>> GetKvkAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<KvkDto>($"/kingdoms/{kid}/kvk", ct);

    public Task<MightPulseResult<KvkScoresDto>> GetKvkScoresAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<KvkScoresDto>($"/kingdoms/{kid}/kvk/scores", ct);

    public Task<MightPulseResult<KvkMatchupsDto>> GetKvkMatchupsAsync(
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<KvkMatchupsDto>("/kvk/matchups", ct);

    public Task<MightPulseResult<TransferIndexDto>> GetTransfersAsync(
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<TransferIndexDto>("/transfers", ct);

    public Task<MightPulseResult<TransferGroupDto>> GetTransferGroupAsync(
        string month,
        int group,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<TransferGroupDto>($"/transfers/{Esc(month)}/groups/{Inv(group)}", ct);

    public Task<MightPulseResult<KingdomTransfersDto>> GetKingdomTransfersAsync(
        int kid,
        string month,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => GetAsync<KingdomTransfersDto>($"/kingdoms/{Inv(kid)}/transfers/{Esc(month)}", ct);

    public Task<MightPulseResult<UsageDto>> GetUsageAsync(CancellationToken ct = default) => GetAsync<UsageDto>("/usage", ct);

    private static string Esc(string s) => Uri.EscapeDataString(s);

    /// <summary>One API call inside a "MightPulse GET" span tagged with the path (no query, no key) and the outcome.</summary>
    private async Task<MightPulseResult<T>> GetAsync<T>(string pathAndQuery, CancellationToken ct)
    {
        using var activity = Diagnostics.Telemetry.Source.StartActivity("MightPulse GET", System.Diagnostics.ActivityKind.Client);
        activity?.SetTag("mightpulse.path", pathAndQuery.Split('?', 2)[0]);
        var result = await GetCoreAsync<T>(pathAndQuery, ct).ConfigureAwait(false);
        activity?.SetTag("mightpulse.status", result.Status.ToString());
        if (result.ErrorCode is { } error)
            activity?.SetTag("mightpulse.error", error);
        if (result.Status is not (MightPulseStatus.Ok or MightPulseStatus.NotFound or MightPulseStatus.Pending))
            activity?.SetStatus(System.Diagnostics.ActivityStatusCode.Error);
        return result;
    }

    private async Task<MightPulseResult<T>> GetCoreAsync<T>(string pathAndQuery, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, _options.BaseUrl.TrimEnd('/') + pathAndQuery);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (!string.IsNullOrEmpty(_apiKey))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);

        HttpResponseMessage resp;
        string body;
        try
        {
            resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "timeout");
        }
        catch (HttpRequestException)
        {
            return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "network");
        }

        using (resp)
        {
            if (RateLimitSnapshot.FromHeaders(resp.Headers) is { } snap)
                RaiseRateLimitObserved(snap);

            JsonDocument? doc = null;
            JsonElement? root = null;
            try
            {
                if (!string.IsNullOrWhiteSpace(body))
                {
                    doc = JsonDocument.Parse(body);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object)
                        root = doc.RootElement;
                }
            }
            catch (JsonException) { }

            using (doc)
            {
                var freeCall = IsFreeFollowup(resp);
                var code = (int)resp.StatusCode;
                var errorCode = Str(root, "error") ?? Str(root, "code");
                TimeSpan? retryAfter = HeaderRetryAfter(resp);
                if (retryAfter is null && Num(root, "retry_after") is { } secs)
                    retryAfter = ClampRetryAfter(
                        TimeSpan.FromSeconds(Math.Clamp(double.IsNaN(secs) ? 0 : secs, 0, MaxRetryAfter.TotalSeconds))
                    );
                else if (retryAfter is { } ra)
                    retryAfter = ClampRetryAfter(ra);

                // KvK scores not published yet: an expected "no data", whatever the status code, so it can never
                // count as an API failure (and trip the breaker).
                if (errorCode == ScoresUnavailable)
                    return new MightPulseResult<T>(MightPulseStatus.NotFound, RetryAfter: retryAfter, ErrorCode: errorCode);

                if (code == 200)
                {
                    if (root is null)
                        return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "invalid_body");
                    if (Bool(root, "pending") == true)
                        return new MightPulseResult<T>(MightPulseStatus.Pending, RetryAfter: retryAfter, FreeCall: freeCall);
                    T? value;
                    try
                    {
                        value = root.Value.Deserialize<T>(MightPulseJson.Options);
                    }
                    catch (JsonException)
                    {
                        return new MightPulseResult<T>(MightPulseStatus.Unavailable, ErrorCode: "invalid_body");
                    }
                    return new MightPulseResult<T>(
                        MightPulseStatus.Ok,
                        value,
                        IsStale: Bool(root, "fresh") == false,
                        AgeSeconds: Num(root, "age_seconds") is { } age && !double.IsNaN(age)
                            ? (int)Math.Clamp(age, 0, int.MaxValue)
                            : null,
                        RetryAfter: retryAfter,
                        UpdateQueued: UpdateOnItsWay(root),
                        FreeCall: freeCall
                    );
                }

                var status = code switch
                {
                    202 => MightPulseStatus.Pending,
                    400 or 422 => MightPulseStatus.InvalidRequest,
                    401 => MightPulseStatus.Unauthorized,
                    403 => MightPulseStatus.Forbidden,
                    404 => MightPulseStatus.NotFound,
                    429 => MightPulseStatus.QuotaExhausted,
                    503 when errorCode == "lookup_failed" => MightPulseStatus.LookupFailed,
                    _ => MightPulseStatus.Unavailable,
                };
                return new MightPulseResult<T>(status, RetryAfter: retryAfter, ErrorCode: errorCode, FreeCall: freeCall);
            }
        }
    }

    /// <summary>
    /// Whether the same call would bring newer data in a moment (and is free then). An older copy alone does not say so: its update may
    /// have been refused or failed (<c>cooldown</c>, <c>skipped</c>, <c>failed</c>, <c>expired</c>). A list of players counts its states instead.
    /// </summary>
    private static bool UpdateOnItsWay(JsonElement? root) =>
        root is { } o && o.TryGetProperty("refresh", out var counts) && counts.ValueKind == JsonValueKind.Object
            ? Envelope.RunningStates.Any(state => Num(counts, state) > 0)
            : Envelope.IsUpdateOnItsWay(Str(root, "refresh"), Bool(root, "fresh"));

    private static bool IsFreeFollowup(HttpResponseMessage resp) =>
        resp.Headers.TryGetValues(FreeFollowupHeader, out var v) && v.Any(x => x.Trim() == "1");

    /// <summary>Upper bound for any server-supplied Retry-After, so absurd values cannot overflow or block for years.</summary>
    public static readonly TimeSpan MaxRetryAfter = TimeSpan.FromDays(1);

    private static TimeSpan ClampRetryAfter(TimeSpan t) =>
        t < TimeSpan.Zero ? TimeSpan.Zero
        : t > MaxRetryAfter ? MaxRetryAfter
        : t;

    /// <summary>A throwing subscriber must never lose the response, nor stop other subscribers.</summary>
    private void RaiseRateLimitObserved(RateLimitSnapshot snap)
    {
        var handlers = RateLimitObserved;
        if (handlers is null)
            return;
        foreach (var h in handlers.GetInvocationList())
        {
            try
            {
                ((Action<RateLimitSnapshot>)h)(snap);
            }
            catch
            { /* subscriber bug; the response is still valid */
            }
        }
    }

    private static TimeSpan? HeaderRetryAfter(HttpResponseMessage resp)
    {
        var ra = resp.Headers.RetryAfter;
        if (ra?.Delta is { } delta)
            return delta;
        if (ra?.Date is { } date)
        {
            var diff = date - DateTimeOffset.UtcNow;
            return diff > TimeSpan.Zero ? diff : TimeSpan.Zero;
        }
        return null;
    }

    private static string? Str(JsonElement? e, string name) =>
        e is { } o && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

    private static double? Num(JsonElement? e, string name) =>
        e is { } o && o.TryGetProperty(name, out var p) && p.ValueKind == JsonValueKind.Number ? p.GetDouble() : null;

    private static bool? Bool(JsonElement? e, string name) =>
        e is { } o && o.TryGetProperty(name, out var p) && (p.ValueKind == JsonValueKind.True || p.ValueKind == JsonValueKind.False)
            ? p.GetBoolean()
            : null;
}
