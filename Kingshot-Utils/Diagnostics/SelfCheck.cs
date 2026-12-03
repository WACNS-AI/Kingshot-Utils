namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// <c>dotnet Kingshot-Utils.dll --healthcheck</c>, run by the container's health check. Asks the running site for
/// <c>/healthz</c> and exits. Any HTTP answer means the process is alive, even a 503 from a database outage, so an outage
/// never restarts the app. No answer in time, or a refused connection, means it is hung or down.
/// </summary>
public static class SelfCheck
{
    public const string Flag = "--healthcheck";

    /// <summary>
    /// Longer than the database limit inside <c>/healthz</c> (3 s, then the query is cancelled, which can take a little
    /// longer against a hung MySQL), so a hung database is answered with 503 before the probe gives up. Shorter than the
    /// HEALTHCHECK's 10 s <c>--timeout</c> in the Dockerfile.
    /// </summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(8);

    /// <summary>Exit code 0 when the site answers over HTTP at all, 1 otherwise.</summary>
    public static async Task<int> RunAsync(
        HttpMessageHandler? handler = null,
        string url = "http://127.0.0.1:8080/healthz",
        TimeSpan? timeout = null
    )
    {
        var limit = timeout ?? DefaultTimeout;
        using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        using var cancel = new CancellationTokenSource(limit);
        try
        {
            // WaitAsync also gives up on a handler that ignores cancellation.
            using var response = await client.GetAsync(url, cancel.Token).WaitAsync(limit);
            return 0;
        }
        catch (Exception)
        {
            return 1;
        }
    }
}
