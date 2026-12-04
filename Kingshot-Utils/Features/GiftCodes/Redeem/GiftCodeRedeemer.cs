using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>What the game's gift-code service said about one code for one player.</summary>
public enum RedeemOutcome
{
    Success,
    AlreadyRedeemed,

    /// <summary>The service does not know the player (or the kingdom does not match).</summary>
    InvalidId,

    /// <summary>The code is unusable for everyone: expired, unknown, or out of claims.</summary>
    CodeDead,

    /// <summary>Refused for another reason (a level or VIP requirement, for example). Final for this player and code.</summary>
    Rejected,

    /// <summary>The service asked to slow down (429, "too frequent"). Retry after a pause; not the player's fault.</summary>
    RateLimited,

    /// <summary>Timeout, network error, 5xx or an unreadable answer. Retried later.</summary>
    Failed,

    /// <summary>The service wants a captcha solved. Never attempted automatically; the player redeems on the official page.</summary>
    NeedsManual,
}

/// <param name="ExitProblem">
/// The proxy, not the game, failed (could not connect, refused its credentials, timed out). The player is not charged an
/// attempt; the exit cools down and the row is tried again over another one.
/// </param>
public sealed record RedeemAnswer(RedeemOutcome Outcome, string? Message, bool ExitProblem = false);

/// <summary>Redeems one code for one player through the official gift-code page's backend, over the given exit.</summary>
public interface IGiftCodeRedeemer
{
    Task<RedeemAnswer> RedeemAsync(string fid, int kid, string code, RedeemExit via, CancellationToken ct);
}

/// <summary>
/// The Century Games gift-code service, as the official redemption page calls it (protocol learned from the public
/// projects Judson-web/kingshot-auto-redeemer and AnyoneClown/kingshot-explorer): a form POST of <c>fid</c>, <c>cdk</c>,
/// <c>kid</c> and <c>time</c>, signed with an MD5 of the sorted fields and the page's public signing value. One attempt
/// per call: pacing and retries belong to <see cref="GiftRedeemService"/>. A captcha answer is reported, never solved.
/// </summary>
public sealed class CenturyGamesRedeemer(IHttpClientFactory http, ISiteSettingsService settings, TimeProvider time) : IGiftCodeRedeemer
{
    public const string ClientName = "gift-redeem";
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public async Task<RedeemAnswer> RedeemAsync(string fid, int kid, string code, RedeemExit via, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct).ConfigureAwait(false);
        var fields = SignedFields(fid, kid, code, time.GetUtcNow().ToUnixTimeSeconds(), s.GiftRedeemSigningKey);

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(Timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, s.GiftRedeemEndpoint)
            {
                Content = new FormUrlEncodedContent(fields),
            };
            request.Headers.TryAddWithoutValidation("Accept", "application/json, text/plain, */*");
            request.Headers.TryAddWithoutValidation("User-Agent", "KingshotUtils/1.0 (alliance gift-code helper)");
            using var response = via.Client is { } viaProxy
                ? await viaProxy.SendAsync(request, cts.Token).ConfigureAwait(false)
                : await http.CreateClient(ClientName).SendAsync(request, cts.Token).ConfigureAwait(false);
            if (via.IsProxy && response.StatusCode == HttpStatusCode.ProxyAuthenticationRequired)
                return new RedeemAnswer(RedeemOutcome.Failed, "Proxy refused the credentials (HTTP 407)", ExitProblem: true);
            var body = await response.Content.ReadAsStringAsync(cts.Token).ConfigureAwait(false);
            return Interpret((int)response.StatusCode, body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new RedeemAnswer(RedeemOutcome.Failed, via.IsProxy ? "Timed out through the proxy" : "Timed out", via.IsProxy);
        }
        catch (HttpRequestException ex)
        {
            return via.IsProxy
                ? new RedeemAnswer(RedeemOutcome.Failed, Cap("Proxy error: " + ex.Message), ExitProblem: true)
                : new RedeemAnswer(RedeemOutcome.Failed, "Network error");
        }
    }

    /// <summary>The form fields with their <c>sign</c>: MD5 (lowercase hex) of <c>k=v</c> pairs sorted by name, joined by &amp;, then the signing value.</summary>
    public static IReadOnlyList<KeyValuePair<string, string>> SignedFields(
        string fid,
        int kid,
        string code,
        long unixSeconds,
        string signingKey
    )
    {
        var fields = new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            ["cdk"] = code,
            ["fid"] = fid,
            ["kid"] = kid.ToString(CultureInfo.InvariantCulture),
            ["time"] = unixSeconds.ToString(CultureInfo.InvariantCulture),
        };
        var text = string.Join("&", fields.Select(f => f.Key + "=" + f.Value)) + signingKey;
#pragma warning disable CA5351 // MD5 is what the service's signing scheme uses; it protects nothing of ours.
        var sign = Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(text)));
#pragma warning restore CA5351
        return [.. fields, new("sign", sign)];
    }

    /// <summary>Maps the service's answer (HTTP status and JSON <c>{code, msg, err_code}</c>) to an outcome.</summary>
    public static RedeemAnswer Interpret(int httpStatus, string body)
    {
        if (httpStatus == (int)HttpStatusCode.TooManyRequests)
            return new RedeemAnswer(RedeemOutcome.RateLimited, "HTTP 429");

        string msg;
        string errCode;
        int? code;
        try
        {
            using var doc = JsonDocument.Parse(body);
            var root = doc.RootElement;
            msg = root.TryGetProperty("msg", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() ?? "" : "";
            errCode = root.TryGetProperty("err_code", out var e) ? e.ToString() : "";
            code = root.TryGetProperty("code", out var c) && c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out var ci) ? ci : null;
        }
        catch (JsonException)
        {
            return new RedeemAnswer(RedeemOutcome.Failed, $"Unreadable answer (HTTP {httpStatus})");
        }

        if (httpStatus >= 500)
            return new RedeemAnswer(RedeemOutcome.Failed, $"HTTP {httpStatus}");

        var status = string.Join(
            ' ',
            msg.Trim().TrimEnd('.').Replace('_', ' ').ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)
        );
        var message = Cap(string.IsNullOrEmpty(status) ? "HTTP " + httpStatus : status + (errCode.Length > 0 ? " (" + errCode + ")" : ""));

        if (status.Contains("CAPTCHA", StringComparison.Ordinal))
            return new RedeemAnswer(RedeemOutcome.NeedsManual, message);
        if (code == 0 && errCode is "" or "0" || status == "SUCCESS")
            return new RedeemAnswer(RedeemOutcome.Success, message);
        // "Same type exchange": this reward type was already claimed by the account.
        if (status is "RECEIVED" or "SAME TYPE EXCHANGE" || errCode is "40008" or "40011")
            return new RedeemAnswer(RedeemOutcome.AlreadyRedeemed, message);
        if (status is "TOO FREQUENT" or "TIMEOUT RETRY" || errCode == "40019")
            return new RedeemAnswer(RedeemOutcome.RateLimited, message);
        if (status is "TIME ERROR" or "CDK NOT FOUND" or "USED" || errCode is "40007" or "40014" or "40005")
            return new RedeemAnswer(RedeemOutcome.CodeDead, message);
        if (
            status is "ROLE NOT EXIST" or "USER INFO ERROR"
            || errCode == "40020"
            || errCode == "40001" && status.Contains("NOT EXIST", StringComparison.Ordinal)
        )
            return new RedeemAnswer(RedeemOutcome.InvalidId, message);
        if (status is "NOT LOGIN" or "SIGN ERROR")
            return new RedeemAnswer(RedeemOutcome.Failed, message);
        return new RedeemAnswer(RedeemOutcome.Rejected, message);
    }

    private static string Cap(string s) => s.Length <= 200 ? s : s[..200];
}
