using System.Globalization;
using Kingshot_Utils.GiftCodes.Sources;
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
/// the source is never paused: a refusal is reported for that call only, and the next call tries again.
/// </summary>
public sealed class MightPulseSiteSource(
    IHttpClientFactory http,
    ISiteSettingsService settings,
    TimeProvider time,
    ILogger<MightPulseSiteSource>? logger = null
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

    public async Task<SiteFetch<T>> TryGetAsync<T>(MightPulseResource resource, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var kind = KindOf(resource, typeof(T));
        if (!s.SiteSourceEnabled || kind is null || !s.SiteSourceKinds.Contains(kind, StringComparer.OrdinalIgnoreCase))
            return new SiteFetch<T>(SiteOutcome.Skipped);
        var baseUrl = s.SiteSourceBaseUrl.TrimEnd('/');
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out _))
            return new SiteFetch<T>(SiteOutcome.Skipped);

        var fetched = resource switch
        {
            PlayerResource p => await PlayerAsync(p, baseUrl, s, ct).ConfigureAwait(false),
            AllianceResource a => await ReadAsync(
                    baseUrl,
                    "/api/alliances/lookup?kid=" + a.Kid.ToString(CultureInfo.InvariantCulture) + "&slug=" + Uri.EscapeDataString(a.Tag),
                    s,
                    j => (SiteMapper.Alliance(j), SiteMapper.AllianceDataTime(j)),
                    ct
                )
                .ConfigureAwait(false),
            KvkScoresResource k => await ReadAsync(
                    baseUrl,
                    "/api/kvk/scores/" + k.Kid.ToString(CultureInfo.InvariantCulture),
                    s,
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

    private async Task<SiteFetch<object>> PlayerAsync(PlayerResource p, string baseUrl, SiteSettings s, CancellationToken ct)
    {
        var uid = p.Id;
        if (p.IdType == PlayerIdType.GovernorId)
        {
            var search = await GetAsync(baseUrl, "/api/search?q=" + Uri.EscapeDataString(p.Id) + "&limit=10&live=0", s, ct)
                .ConfigureAwait(false);
            if (search.Body is null)
                return new SiteFetch<object>(search.Outcome);
            if (SiteMapper.SearchUid(search.Body, p.Id) is not { } found)
                return new SiteFetch<object>(search.Body.TrimStart().StartsWith('{') ? SiteOutcome.NotIndexed : SiteOutcome.Unreadable);
            uid = found.ToString(CultureInfo.InvariantCulture);
        }

        return await ReadAsync(
                baseUrl,
                "/api/players/" + Uri.EscapeDataString(uid),
                s,
                j => (SiteMapper.Player(j), SiteMapper.PlayerDataTime(j)),
                ct
            )
            .ConfigureAwait(false);
    }

    private async Task<SiteFetch<object>> ReadAsync(
        string baseUrl,
        string pathAndQuery,
        SiteSettings s,
        Func<string, (object? Value, DateTimeOffset? DataTime)> map,
        CancellationToken ct
    )
    {
        var page = await GetAsync(baseUrl, pathAndQuery, s, ct).ConfigureAwait(false);
        if (page.Body is null)
            return new SiteFetch<object>(page.Outcome);
        var (value, dataTime) = map(page.Body);
        return value is null ? new SiteFetch<object>(SiteOutcome.Unreadable) : new SiteFetch<object>(SiteOutcome.Ok, value, dataTime);
    }

    /// <summary>One paced GET. Body is null when it failed; the outcome says why.</summary>
    private async Task<(string Outcome, string? Body)> GetAsync(string baseUrl, string pathAndQuery, SiteSettings s, CancellationToken ct)
    {
        if (s.SiteSourceRespectRobots && !(await RobotsAsync(baseUrl, s, ct).ConfigureAwait(false)).IsAllowed(pathAndQuery))
            return (SiteOutcome.Robots, null);

        if (!await TakeTurnAsync(s, ct).ConfigureAwait(false))
            return (SiteOutcome.Busy, null);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(s.SiteSourceTimeoutSeconds, 1, 120)));
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + pathAndQuery);
            request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            request.Headers.TryAddWithoutValidation("Accept", "application/json");
            using var response = await http.CreateClient(ClientName).SendAsync(request, cts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
                return (SiteOutcome.Http((int)response.StatusCode), null);
            return (SiteOutcome.Ok, await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (SiteOutcome.Timeout, null);
        }
        catch (HttpRequestException)
        {
            return (SiteOutcome.Network, null);
        }
    }

    /// <summary>
    /// Reserves the next free slot under <see cref="SiteSettings.SiteSourcePerMinute"/> (shared by the whole site) and waits
    /// for it; false, with nothing reserved, when that slot is more than <see cref="SiteSettings.SiteSourceMaxWaitSeconds"/>
    /// away, so a visitor's page goes to the API instead of queueing behind a burst.
    /// </summary>
    private async Task<bool> TakeTurnAsync(SiteSettings s, CancellationToken ct)
    {
        TimeSpan wait;
        await _paceGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            var start = _nextTurn > now ? _nextTurn : now;
            wait = start - now;
            if (wait > TimeSpan.FromSeconds(Math.Clamp(s.SiteSourceMaxWaitSeconds, 0, 300)))
                return false;
            _nextTurn = start + TimeSpan.FromSeconds(60.0 / Math.Clamp(s.SiteSourcePerMinute, 1, 60));
        }
        finally
        {
            _paceGate.Release();
        }

        if (wait > TimeSpan.Zero)
            await Task.Delay(wait, time, ct).ConfigureAwait(false);
        return true;
    }

    private async Task<RobotsRules> RobotsAsync(string baseUrl, SiteSettings s, CancellationToken ct)
    {
        await _robotsGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var now = time.GetUtcNow();
            if (_robots is { } cached && cached.Base == baseUrl && now - cached.At < RobotsTtl)
                return cached.Rules;

            var rules = RobotsRules.AllowAll;
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(s.SiteSourceTimeoutSeconds, 1, 120)));
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, baseUrl + "/robots.txt");
                request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                using var response = await http.CreateClient(ClientName).SendAsync(request, cts.Token).ConfigureAwait(false);
                if (response.IsSuccessStatusCode)
                    rules = RobotsRules.Parse(await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false), RobotsToken);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested)
            {
                logger?.LogInformation(ex, "MightPulse website robots.txt could not be read; treating it as allowing everything");
            }

            _robots = (baseUrl, now, rules);
            return rules;
        }
        finally
        {
            _robotsGate.Release();
        }
    }
}
