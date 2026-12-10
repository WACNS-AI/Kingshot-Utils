using System.Collections.Concurrent;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.FeatureUse;

/// <summary>One counter cell: a week, a feature, a language and a role. Nothing else is kept.</summary>
public readonly record struct FeatureUseKey(DateOnly Week, string Feature, string Lang, string Role);

/// <summary>
/// Counts page views in memory and adds them to <c>feature_use</c> every few seconds (one multi-row upsert), and deletes weeks past the
/// retention about once an hour. A request only increments a number; it never waits for the database, and a failed save keeps the counts
/// for the next try.
/// </summary>
public sealed class FeatureUseCounter(IMySqlDb db, ISettings settings, TimeProvider time, ILogger<FeatureUseCounter>? logger = null) : BackgroundService
{
    private const int ChunkSize = 200;
    private static readonly TimeSpan PruneEvery = TimeSpan.FromHours(1);

    private sealed class Cell
    {
        public long Hits;
    }

    private readonly ConcurrentDictionary<FeatureUseKey, Cell> _cells = new();
    private readonly SemaphoreSlim _gate = new(1, 1);
    private DateTime _lastPrune = DateTime.MinValue;

    public void Add(FeatureUseKey key)
    {
        var cell = _cells.GetOrAdd(key, static _ => new Cell());
        Interlocked.Increment(ref cell.Hits);
    }

    /// <summary>Counts waiting to be saved (tests and the status of a flush).</summary>
    public long Pending => _cells.Values.Sum(c => Interlocked.Read(ref c.Hits));

    protected override Task ExecuteAsync(CancellationToken stoppingToken) => DbLane.RunInBackgroundAsync(() => LoopAsync(stoppingToken));

    private async Task LoopAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(1, settings.Current(FeatureUseSettings.FlushSeconds))), time, stoppingToken).ConfigureAwait(false);
                try
                {
                    await FlushAsync(stoppingToken).ConfigureAwait(false);
                    await PruneIfDueAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
                {
                    logger?.LogWarning(ex, "Saving the feature-use counts failed; they are kept for the next try");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }

        try
        {
            await FlushAsync(CancellationToken.None).ConfigureAwait(false); // whatever was counted before shutdown
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "The last feature-use counts could not be saved");
        }
    }

    /// <summary>Adds everything counted so far to the table. A failed chunk is put back, so nothing is lost on a database hiccup.</summary>
    public async Task FlushAsync(CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var taken = new List<(FeatureUseKey Key, long Hits)>();
            foreach (var (key, cell) in _cells)
            {
                var hits = Interlocked.Exchange(ref cell.Hits, 0);
                if (hits > 0)
                    taken.Add((key, hits));
            }

            var oldest = FeatureUseClassifier.WeekStart(time.GetUtcNow().UtcDateTime).AddDays(-14);
            foreach (var (key, cell) in _cells)
            {
                if (key.Week < oldest && Interlocked.Read(ref cell.Hits) == 0)
                    _cells.TryRemove(key, out _);
            }

            for (var from = 0; from < taken.Count; from += ChunkSize)
            {
                var chunk = taken.Skip(from).Take(ChunkSize).ToList();
                try
                {
                    await SaveAsync(chunk, ct).ConfigureAwait(false);
                }
                catch
                {
                    foreach (var (key, hits) in taken.Skip(from))
                        Interlocked.Add(ref _cells.GetOrAdd(key, static _ => new Cell()).Hits, hits);
                    throw;
                }
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task SaveAsync(List<(FeatureUseKey Key, long Hits)> rows, CancellationToken ct)
    {
        var sql = new System.Text.StringBuilder("INSERT INTO feature_use (week_start, feature, lang, role, hits) VALUES ");
        var args = new Dapper.DynamicParameters();
        for (var i = 0; i < rows.Count; i++)
        {
            if (i > 0)
                sql.Append(',');
            sql.Append(System.Globalization.CultureInfo.InvariantCulture, $"(@w{i},@f{i},@l{i},@r{i},@h{i})");
            args.Add($"w{i}", rows[i].Key.Week.ToDateTime(TimeOnly.MinValue));
            args.Add($"f{i}", rows[i].Key.Feature);
            args.Add($"l{i}", rows[i].Key.Lang);
            args.Add($"r{i}", rows[i].Key.Role);
            args.Add($"h{i}", rows[i].Hits);
        }

        sql.Append(" AS new ON DUPLICATE KEY UPDATE hits = feature_use.hits + new.hits");
        await db.ExecuteAsync(sql.ToString(), args, ct).ConfigureAwait(false);
    }

    private async Task PruneIfDueAsync(CancellationToken ct)
    {
        var now = time.GetUtcNow().UtcDateTime;
        if (now - _lastPrune < PruneEvery)
            return;
        _lastPrune = now;
        var weeks = settings.Current(FeatureUseSettings.RetentionWeeks);
        if (weeks <= 0)
            return;
        var cutoff = FeatureUseClassifier.WeekStart(now).AddDays(-7 * weeks).ToDateTime(TimeOnly.MinValue);
        await db.ExecuteAsync("DELETE FROM feature_use WHERE week_start < @cutoff", new { cutoff }, ct).ConfigureAwait(false);
    }
}
