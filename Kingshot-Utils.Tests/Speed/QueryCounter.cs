using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>
/// Counts the SQL commands the site runs against one database. Every site has its own throwaway database, so the count
/// includes what the request runs and what background lanes run for it, and no other test's commands. A command is an
/// "Execute" activity of the MySqlConnector source, tagged <c>db.name</c> with the database's name.
/// <para>
/// A request measured through <see cref="CountedAsync(Func{Task}, Func{ActivityTraceId, Task})"/> carries a trace id of its
/// own (the <c>traceparent</c> header), and its window counts only commands of that trace plus commands that belong to no
/// request at all (the writers' flush, a background lane the request fed). A command started under another request's trace
/// (a late tail of an earlier request) is not this request's, and is left out.
/// </para>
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
    private readonly ConcurrentQueue<string> _window = new();
    private int _count;
    private int _all;

    // The trace of the request being measured (boxed, so the listener's threads read it whole); null outside such a window.
    private volatile StrongBox<ActivityTraceId>? _trace;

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
                Interlocked.Increment(ref _all);
                if (_trace is { } trace && a.ParentId is not null && a.TraceId != trace.Value)
                    return; // started under another request's trace
                _window.Enqueue(sql);
                Interlocked.Increment(ref _count);
            },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public static QueryCounter Start(string databaseName) => new(databaseName);

    /// <summary>Commands run against this database so far (outside a measured window: all of them).</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>The commands counted in the last measured window, in the order they ended (for a failure message).</summary>
    public IReadOnlyList<string> LastStatements { get; private set; } = [];

    /// <summary>
    /// Waits until the count has not changed for a short run of polls, so the site's queued follow-up work is done. Bounded:
    /// a site that keeps working fails the test instead of hanging it. <paramref name="settlePolls"/> is how many polls in a
    /// row must agree: <see cref="SettlePolls"/> where the count itself is what a test asserts.
    /// </summary>
    public async Task WaitForQuietAsync(int settlePolls = SettlePolls)
    {
        var last = Volatile.Read(ref _all);
        var unchanged = 0;
        var quiet = await Eventually.UntilAsync(
            () =>
            {
                var now = Volatile.Read(ref _all);
                unchanged = now == last ? unchanged + 1 : 0;
                last = now;
                return unchanged >= settlePolls;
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

    /// <summary>
    /// The commands one request causes, as <see cref="CountedAsync(Func{Task}, Func{Task})"/>, for a request sent with the
    /// trace id it is given (as its <c>traceparent</c>). Commands of any other request's trace are not counted.
    /// </summary>
    public async Task<int> CountedAsync(Func<Task> flush, Func<ActivityTraceId, Task> request)
    {
        await flush();
        await WaitForQuietAsync();
        var trace = ActivityTraceId.CreateRandom();
        _window.Clear();
        _trace = new StrongBox<ActivityTraceId>(trace);
        try
        {
            var before = Count;
            await request(trace);
            await flush();
            await WaitForQuietAsync();
            LastStatements = _window.ToList();
            return Count - before;
        }
        finally
        {
            _trace = null;
        }
    }

    public void Dispose() => _listener.Dispose();
}
