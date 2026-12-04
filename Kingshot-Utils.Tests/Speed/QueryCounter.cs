using System.Diagnostics;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>
/// Counts the SQL commands the site runs against one database. Every site has its own throwaway database, so the count
/// includes what the request runs and what background lanes run for it, and no other test's commands. A command is an
/// "Execute" activity of the MySqlConnector source, tagged <c>db.name</c> with the database's name.
/// </summary>
internal sealed class QueryCounter : IDisposable
{
    /// <summary>How many polls in a row must see the same count before the site counts as quiet (about 160 ms).</summary>
    private const int SettlePolls = 8;

    private static readonly TimeSpan QuietCap = TimeSpan.FromSeconds(20);

    /// <summary>
    /// Statements the site runs on its own clock that no page causes, and that cannot be turned off by a setting. Each is
    /// excluded by its exact start, and nothing else is.
    /// </summary>
    private static readonly string[] ExcludedStatements =
    [
        // ResourceViews deletes view counts older than its fixed 91-day window on its first timer tick after start, then
        // hourly. The window is a constant in the code, not an admin setting, so there is no switch: a page whose window
        // catches that one delete would count one more command.
        "DELETE FROM resource_views WHERE hour_utc < ",
        // The request log, the API call log and the website log each prune on their first 2-second timer tick after the site
        // starts, then hourly. A test that takes about two seconds from start to the measured request catches that tick in
        // its window on some runs: three deletes (one per log) more, and the count flips between runs. The retention is an
        // admin setting, but it is on by default and the tick is on the clock, not caused by the page.
        "DELETE FROM request_log WHERE utc < ",
        "DELETE FROM api_calls WHERE utc < ",
        "DELETE FROM site_requests WHERE utc < ",
    ];

    private readonly string _databaseName;
    private readonly ActivityListener _listener;
    private int _count;

    private QueryCounter(string databaseName)
    {
        _databaseName = databaseName;
        _listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "MySqlConnector",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                if (a.DisplayName != "Execute" || a.GetTagItem("db.name") as string != _databaseName)
                    return;
                var sql = a.GetTagItem("db.statement") as string ?? "";
                if (ExcludedStatements.Any(prefix => sql.StartsWith(prefix, StringComparison.Ordinal)))
                    return;
                Interlocked.Increment(ref _count);
            },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public static QueryCounter Start(string databaseName) => new(databaseName);

    /// <summary>Commands run against this database so far.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>
    /// Waits until the count has not changed for a short run of polls, so the site's queued follow-up work is done. Bounded:
    /// a site that keeps working fails the test instead of hanging it.
    /// </summary>
    public async Task WaitForQuietAsync()
    {
        var last = Count;
        var unchanged = 0;
        var quiet = await Eventually.UntilAsync(
            () =>
            {
                var now = Count;
                unchanged = now == last ? unchanged + 1 : 0;
                last = now;
                return unchanged >= SettlePolls;
            },
            QuietCap
        );
        Assert.True(quiet, $"the site kept running SQL for more than {QuietCap.TotalSeconds} s; it never went quiet");
    }

    /// <summary>
    /// The commands <paramref name="request"/> causes. The writers are flushed and the site waited out before the count is
    /// read, so the rows of earlier requests are not counted here; the same again after the request writes its own rows.
    /// </summary>
    public async Task<int> CountedAsync(Func<Task> flush, Func<Task> request)
    {
        await flush();
        await WaitForQuietAsync();
        var before = Count;
        await request();
        await flush();
        await WaitForQuietAsync();
        return Count - before;
    }

    public void Dispose() => _listener.Dispose();
}
