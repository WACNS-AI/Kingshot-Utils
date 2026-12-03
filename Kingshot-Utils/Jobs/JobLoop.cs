using Kingshot_Utils.Data;

namespace Kingshot_Utils.Jobs;

/// <summary>
/// The wake-up loop every periodic job shares: wait <c>tick</c>, run <c>work</c>, repeat. A failure in <c>work</c>, a
/// timeout-style cancellation included, is logged and the loop carries on; only cancellation of the stopping token ends it,
/// and then it returns normally, so a job can never take the site down.
/// </summary>
public static class JobLoop
{
    public static async Task RunAsync(
        string name,
        TimeSpan tick,
        TimeProvider time,
        ILogger? logger,
        Func<CancellationToken, Task> work,
        CancellationToken stoppingToken
    )
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(tick, time, stoppingToken).ConfigureAwait(false);
                if (stoppingToken.IsCancellationRequested)
                    break;
                await DbLane.RunInBackgroundAsync(() => work(stoppingToken)).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger?.LogWarning(ex, "The {Job} job failed; it will run again at the next tick", name);
            }
        }
    }
}
