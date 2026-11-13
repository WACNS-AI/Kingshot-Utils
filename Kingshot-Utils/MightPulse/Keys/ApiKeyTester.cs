using Microsoft.Extensions.Options;

namespace Kingshot_Utils.MightPulse.Keys;

/// <summary>Checks a candidate key against the live API before it is saved.</summary>
public interface IApiKeyTester
{
    Task<MightPulseStatus> TestAsync(string key, CancellationToken ct = default);
}

public sealed class ApiKeyTester(IHttpClientFactory httpFactory, IOptions<MightPulseOptions> options) : IApiKeyTester
{
    public async Task<MightPulseStatus> TestAsync(string key, CancellationToken ct = default)
    {
        var opts = new MightPulseOptions { BaseUrl = options.Value.BaseUrl, Timeout = options.Value.Timeout, ApiKey = key };
        var http = httpFactory.CreateClient("api-key-test");
        http.Timeout = opts.Timeout;
        var client = new MightPulseHttpClient(http, Options.Create(opts));
        try
        {
            return (await client.GetUsageAsync(ct)).Status;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return MightPulseStatus.Unavailable;
        }
    }
}
