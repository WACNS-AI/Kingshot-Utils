using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>
/// Runs every registered source in parallel (each with its own time limit), drops the groups the owner switched off, hides snoozed items, sorts,
/// and caches the result in memory for <c>admin.queue.cache_seconds</c>. A source that throws or times out becomes a "could not check" entry
/// and the rest still show; such a result is not cached, so "Try again" really tries again. The queue only reports: it never pauses anything.
/// </summary>
public sealed class NeedsYouService(
    IEnumerable<INeedsYouSource> sources,
    AdminQueueSnoozeStore snoozes,
    ISettings settings,
    TimeProvider time,
    ILogger<NeedsYouService> logger
) : INeedsYouService
{
    private readonly object _gate = new();
    private (NeedsYouResult Result, DateTime ExpiresUtc, long Version)? _cached;
    private long _version;

    public void Invalidate()
    {
        lock (_gate)
        {
            _cached = null;
            _version++;
        }
    }

    public async Task<NeedsYouResult> GetAsync(CancellationToken ct = default)
    {
        var now = time.GetUtcNow().UtcDateTime;
        lock (_gate)
        {
            if (_cached is { } c && c.ExpiresUtc > now)
                return c.Result;
        }

        long version;
        lock (_gate)
            version = _version;

        var result = await BuildAsync(now, ct);
        var ttl = await settings.GetAsync(AdminQueueSettings.CacheSeconds, ct);
        if (ttl > 0 && result.Failed.Count == 0)
        {
            lock (_gate)
            {
                // A change that arrived while this was being built makes it stale at once: do not store it.
                if (_version == version)
                    _cached = (result, now.AddSeconds(ttl), version);
            }
        }
        return result;
    }

    public async Task<bool> SnoozeAsync(string key, int hours, string? by, CancellationToken ct = default)
    {
        var choices = await settings.GetAsync(AdminQueueSettings.SnoozeHours, ct);
        if (!choices.Contains(hours))
            return false;
        var current = await GetAsync(ct);
        var item = current.Items.FirstOrDefault(i => i.Key == key) ?? current.Snoozed.FirstOrDefault(i => i.Key == key);
        if (item is null)
            return false;
        var now = time.GetUtcNow().UtcDateTime;
        await snoozes.SaveAsync(item.Key, now.AddHours(hours), item.Count, by, ct);
        Invalidate();
        return true;
    }

    private async Task<NeedsYouResult> BuildAsync(DateTime now, CancellationToken ct)
    {
        var off = (await settings.GetAsync(AdminQueueSettings.GroupsOff, ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var timeout = TimeSpan.FromMilliseconds(await settings.GetAsync(AdminQueueSettings.SourceTimeoutMs, ct));
        var active = sources.Where(s => !off.Contains(s.Group)).ToList();

        var runs = await Task.WhenAll(active.Select(s => RunAsync(s, now, timeout, ct)));
        var items = runs.Where(r => r.Items is not null).SelectMany(r => r.Items!).Where(i => !off.Contains(i.Group)).ToList();
        var failed = runs.Where(r => r.Items is null).Select(r => new NeedsYouFailure(r.Group)).ToList();

        var stored = await snoozes.ActiveAsync(ct);
        var byKey = stored.ToDictionary(s => s.ItemKey, StringComparer.Ordinal);
        var visible = new List<NeedsYouItem>();
        var hidden = new List<NeedsYouItem>();
        foreach (var item in items)
            (QueueRules.IsSnoozed(byKey.GetValueOrDefault(item.Key), item, now) ? hidden : visible).Add(item);

        return new NeedsYouResult(QueueRules.Sort(visible), QueueRules.Sort(hidden), failed, now);
    }

    private async Task<(string Group, IReadOnlyList<NeedsYouItem>? Items)> RunAsync(INeedsYouSource source, DateTime now, TimeSpan timeout, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            // Task.WhenAny so a source that ignores its token still cannot hold the page past the limit.
            var work = source.ListAsync(now, limit.Token);
            var done = await Task.WhenAny(work, Task.Delay(timeout + TimeSpan.FromMilliseconds(100), ct));
            if (done != work)
            {
                limit.Cancel();
                logger.LogWarning("Queue source {Group} did not answer in {Timeout} ms", source.Group, (int)timeout.TotalMilliseconds);
                _ = work.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                return (source.Group, null);
            }
            return (source.Group, await work);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Queue source {Group} failed", source.Group);
            return (source.Group, null);
        }
    }
}
