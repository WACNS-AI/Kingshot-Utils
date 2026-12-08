using System.Collections.Concurrent;
using System.Net;
using System.Text;

namespace Kingshot_Utils.Features.GiftCodes.Sources;

public enum FetchOutcome
{
    Ok,

    /// <summary>Worth trying again next run (timeout, 5xx, 429, too large).</summary>
    Failed,

    /// <summary>The site refuses automated fetching: a 401/403/451, a challenge page, or robots.txt. Never worked around.</summary>
    Unavailable,
}

/// <param name="RobotsSkipped">True when robots.txt was not read because the owner recorded the site owner's permission for this source.</param>
public sealed record FetchResult(FetchOutcome Outcome, string? Body, int? HttpStatus, string? Error, bool RobotsSkipped = false);

/// <summary>
/// The only HTTP the gift-code sources make. Sends a descriptive User-Agent, obeys robots.txt (cached per host), caps
/// time and size, and reports a blocked site as <see cref="FetchOutcome.Unavailable"/> instead of trying around it.
/// The one exception is a source the owner marked with the site owner's permission (<c>robots_permission</c>): that
/// fetch does not read robots.txt, and says so in <see cref="FetchResult.RobotsSkipped"/>. Blocks and challenge pages
/// still stop it.
/// </summary>
public sealed class GiftCodeFetcher(IHttpClientFactory http, TimeProvider time, ILogger<GiftCodeFetcher>? logger = null)
{
    public const string ClientName = "gift-codes";
    public const string RobotsToken = "KingshotUtils";
    public const string UserAgent = "KingshotUtils/1.0 (gift-code list; respects robots.txt)";
    public const int MaxBytes = 3 * 1024 * 1024;
    public static readonly TimeSpan RobotsLifetime = TimeSpan.FromHours(6);

    // Markers of a challenge or block page (not Cloudflare's passive script, which normal pages carry too).
    private static readonly string[] ChallengeMarkers =
    [
        "<title>Just a moment",
        "<title>Attention Required",
        "cf_chl_opt",
        "cf-chl-widget",
        "id=\"challenge-form\"",
        "<title>Access denied",
    ];

    private readonly ConcurrentDictionary<string, (RobotsRules Rules, DateTimeOffset ExpiresUtc)> _robots = new(
        StringComparer.OrdinalIgnoreCase
    );

    public Task<FetchResult> FetchAsync(string url, TimeSpan timeout, CancellationToken ct) => FetchAsync(url, timeout, false, ct);

    /// <param name="robotsPermission">The source's owner-set permission: skip robots.txt for this fetch only.</param>
    public async Task<FetchResult> FetchAsync(string url, TimeSpan timeout, bool robotsPermission, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            return new FetchResult(FetchOutcome.Failed, null, null, "Not an http(s) address");

        var client = http.CreateClient(ClientName);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            if (!robotsPermission)
            {
                var robots = await RobotsAsync(client, uri, cts.Token).ConfigureAwait(false);
                if (robots is null)
                    return new FetchResult(FetchOutcome.Failed, null, null, "robots.txt could not be read");
                if (!robots.IsAllowed(uri.PathAndQuery))
                    return new FetchResult(FetchOutcome.Unavailable, null, null, "robots.txt does not allow this page");
            }

            using var request = Request(uri, "text/html,application/xhtml+xml,application/json;q=0.9,*/*;q=0.5");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status is 401 or 403 or 451 || response.Headers.Contains("cf-mitigated"))
                return new FetchResult(FetchOutcome.Unavailable, null, status, $"Blocked (HTTP {status})", robotsPermission);
            if (!response.IsSuccessStatusCode)
                return new FetchResult(FetchOutcome.Failed, null, status, $"HTTP {status}", robotsPermission);

            var body = await ReadCappedAsync(response, cts.Token).ConfigureAwait(false);
            if (body is null)
                return new FetchResult(FetchOutcome.Failed, null, status, "Page too large", robotsPermission);
            if (ChallengeMarkers.Any(m => body.Contains(m, StringComparison.OrdinalIgnoreCase)))
                return new FetchResult(FetchOutcome.Unavailable, null, status, "Challenge page (anti-bot)", robotsPermission);
            return new FetchResult(FetchOutcome.Ok, body, status, null, robotsPermission);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new FetchResult(FetchOutcome.Failed, null, null, "Timed out", robotsPermission);
        }
        catch (HttpRequestException ex)
        {
            logger?.LogInformation(ex, "Gift-code source {Url} could not be fetched", url);
            return new FetchResult(FetchOutcome.Failed, null, null, "Network error", robotsPermission);
        }
    }

    /// <summary>The host's rules; null when robots.txt answered 5xx or not at all (try again next run).</summary>
    private async Task<RobotsRules?> RobotsAsync(HttpClient client, Uri page, CancellationToken ct)
    {
        var origin = page.GetLeftPart(UriPartial.Authority);
        var now = time.GetUtcNow();
        if (_robots.TryGetValue(origin, out var cached) && cached.ExpiresUtc > now)
            return cached.Rules;

        RobotsRules rules;
        try
        {
            using var request = Request(new Uri(origin + "/robots.txt"), "text/plain,*/*;q=0.5");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            var status = (int)response.StatusCode;
            if (status >= 500)
                return null;
            // 4xx: no robots.txt, so no rules (RFC 9309 §2.3.1.3).
            rules = response.IsSuccessStatusCode
                ? RobotsRules.Parse(await ReadCappedAsync(response, ct).ConfigureAwait(false), RobotsToken)
                : RobotsRules.AllowAll;
        }
        catch (HttpRequestException)
        {
            return null;
        }

        _robots[origin] = (rules, now + RobotsLifetime);
        return rules;
    }

    private static HttpRequestMessage Request(Uri uri, string accept)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        request.Headers.TryAddWithoutValidation("Accept", accept);
        request.Headers.TryAddWithoutValidation("Accept-Language", "en");
        return request;
    }

    private static async Task<string?> ReadCappedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        await using var stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }

        var charset = response.Content.Headers.ContentType?.CharSet;
        Encoding encoding;
        try
        {
            encoding = string.IsNullOrEmpty(charset) ? Encoding.UTF8 : Encoding.GetEncoding(charset.Trim('"'));
        }
        catch (ArgumentException)
        {
            encoding = Encoding.UTF8;
        }

        return encoding.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>Forgets cached robots.txt rules (the owner's "Try again" on a source).</summary>
    public void ForgetRobots(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
            _robots.TryRemove(uri.GetLeftPart(UriPartial.Authority), out _);
    }
}
