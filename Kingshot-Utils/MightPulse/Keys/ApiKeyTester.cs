using Microsoft.Extensions.Options;

namespace Kingshot_Utils.MightPulse.Keys;

/// <summary>What GET /usage said about a key: whether it works, and whether it is on the Mighty plan (null: not said).</summary>
public sealed record ApiKeyCheck(MightPulseStatus Status, bool? Mighty);

/// <summary>Checks a key against the live API (GET /usage, which costs no quota): before it is saved, and on demand.</summary>
public interface IApiKeyTester
{
    Task<ApiKeyCheck> TestAsync(string key, CancellationToken ct = default);
}

public sealed class ApiKeyTester(IHttpClientFactory httpFactory, IOptions<MightPulseOptions> options) : IApiKeyTester
{
    public async Task<ApiKeyCheck> TestAsync(string key, CancellationToken ct = default)
    {
        var http = httpFactory.CreateClient("api-key-test");
        http.Timeout = options.Value.Timeout;
        var client = new MightPulseHttpClient(http, options, key);
        try
        {
            var usage = await client.GetUsageAsync(ct);
            return new ApiKeyCheck(usage.Status, usage.Status == MightPulseStatus.Ok ? usage.Value?.Mighty : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new ApiKeyCheck(MightPulseStatus.Unavailable, null);
        }
    }
}
