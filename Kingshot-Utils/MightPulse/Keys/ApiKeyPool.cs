using System.Collections.Concurrent;

namespace Kingshot_Utils.MightPulse.Keys;

/// <summary>A key checked out for one call. Holds the secret: never log or render it.</summary>
public sealed record ApiKeyLease(int KeyId, string Secret, QuotaGovernor Governor, CircuitBreaker Breaker)
{
    public string AccountGroup { get; init; } = "default";
    internal long ReservationId { get; init; }

    /// <summary>Until when the call this lease is for is a free second look; null for a call that is charged.</summary>
    internal DateTimeOffset? FreeUntil { get; init; }
    public override string ToString() => $"ApiKeyLease {{ KeyId = {KeyId} }}";
}

/// <summary>What the admin pages show about one key. Never carries the secret.</summary>
public sealed record ApiKeyHealth(
    int KeyId,
    string Label,
    string Last4,
    bool Enabled,
    bool Invalid,
    bool BreakerOpen,
    DateTimeOffset? BlockedUntil,
    RateLimitSnapshot? Latest,
    string AccountGroup = "default",
    string? AccountName = null
);

/// <summary>
/// Spreads calls over keys while enforcing one quota per configured Discord-account group. Keys retain individual circuit breakers,
/// but adding or rotating a key within a group cannot create another allowance. A resource sticks to its key for ten minutes so
/// MightPulse can recognize a free follow-up; when an update was on its way, that follow-up is counted as one request, not in full.
/// Thread-safe singleton.
/// </summary>
public sealed class ApiKeyPool : IDisposable
{
    public static readonly TimeSpan StickyFor = TimeSpan.FromMinutes(10);
    public static readonly TimeSpan DefaultBlock = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan MinBlock = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan TouchEvery = TimeSpan.FromMinutes(1);
    private const int StickyLimit = 5000;

    private sealed class Entry(ApiKeyRecord record, string secret, QuotaGovernor governor, CircuitBreaker breaker)
    {
        public ApiKeyRecord Record { get; set; } = record;
        public QuotaGovernor Governor { get; } = governor;
        public CircuitBreaker Breaker { get; } = breaker;
        public ApiKeyLease Lease { get; } = new(record.Id, secret, governor, breaker) { AccountGroup = record.AccountGroup };
        public DateTimeOffset LastTouch;

        /// <summary>Kinds of resource this key was refused (403, e.g. <c>mighty_required</c> on a free key). The key stays
        /// in use for everything else; the set lives until the key is edited or the site restarts.</summary>
        public ConcurrentDictionary<string, byte> RefusedKinds { get; } = new(StringComparer.Ordinal);
    }

    /// <summary>The kind part of a resource key ("kvk:123" → "kvk").</summary>
    public static string KindOf(string resourceKey) => resourceKey.Split(':', 2)[0];

    private readonly IApiKeyStore _store;
    private readonly TimeProvider _time;
    private readonly ILogger<ApiKeyPool>? _logger;
    private readonly Dictionary<string, QuotaGovernor> _accountGovernors = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _reload = new(1, 1);
    private readonly object _gate = new(); // guards _entries swaps and the sticky map pruning
    private readonly ConcurrentDictionary<string, (int KeyId, DateTimeOffset Until, bool UpdateQueued)> _sticky = new();
    private readonly Dictionary<(string Group, long Reservation), int> _activeKeyByReservation = new();
    private volatile Entry[] _entries = [];
    private volatile bool _loaded;

    public ApiKeyPool(IApiKeyStore store, TimeProvider time, ILogger<ApiKeyPool>? logger = null)
    {
        _store = store;
        _time = time;
        _logger = logger;
        _store.Changed += OnChanged;
    }

    public void Dispose() => _store.Changed -= OnChanged;

    private void OnChanged() => _ = ReloadQuietlyAsync();

    private async Task ReloadQuietlyAsync()
    {
        try
        {
            await ReloadAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Reloading the MightPulse key pool failed");
        }
    }

    /// <summary>Re-reads the usable keys. Keys that survive keep their governor and breaker state.</summary>
    public async Task ReloadAsync(CancellationToken ct = default)
    {
        await _reload.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var usable = await _store.ListUsableAsync(ct).ConfigureAwait(false);
            lock (_gate)
            {
                var old = _entries.ToDictionary(e => e.Record.Id);
                var desiredGroups = usable.Select(u => u.Record.AccountGroup).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var transferredGovernors = new HashSet<QuotaGovernor>();
                var activeGroups = _entries.Select(e => e.Record.AccountGroup).ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var group in desiredGroups)
                {
                    if (activeGroups.Contains(group) || !_accountGovernors.TryGetValue(group, out var inactive))
                        continue;
                    // An old name can alias a renamed live group. If that name is used again, fork its state
                    // instead of permanently coupling two configured accounts.
                    if (activeGroups.Any(other => !other.Equals(group, StringComparison.OrdinalIgnoreCase)
                        && _accountGovernors.TryGetValue(other, out var live) && ReferenceEquals(live, inactive)))
                    {
                        var fork = new QuotaGovernor(_time);
                        fork.MergeStateFrom(inactive);
                        _accountGovernors[group] = fork;
                    }
                }
                _entries = usable
                    .Select(u =>
                    {
                        if (old.TryGetValue(u.Record.Id, out var e) && e.Lease.Secret == u.Secret
                            && string.Equals(e.Record.AccountGroup, u.Record.AccountGroup, StringComparison.OrdinalIgnoreCase))
                        {
                            e.Record = u.Record;
                            return e;
                        }
                        if (!_accountGovernors.TryGetValue(u.Record.AccountGroup, out var governor))
                        {
                            // A whole-group rename keeps its governor, including active calls and a Retry-After block.
                            var previous = old.GetValueOrDefault(u.Record.Id);
                            var wholeRename = previous is not null
                                && !desiredGroups.Contains(previous.Record.AccountGroup)
                                && transferredGovernors.Add(previous.Governor);
                            governor = wholeRename ? previous!.Governor : new QuotaGovernor(_time);
                            _accountGovernors[u.Record.AccountGroup] = governor;
                        }
                        if (old.TryGetValue(u.Record.Id, out var moved) && !ReferenceEquals(moved.Governor, governor))
                            governor.MergeStateFrom(moved.Governor);
                        return new Entry(u.Record, u.Secret, governor, new CircuitBreaker(_time));
                    })
                    .ToArray();
                // Keep governors for temporarily disabled groups so re-enabling a key does not reset its quota.
                _loaded = true;
            }
        }
        finally
        {
            _reload.Release();
        }
    }

    /// <summary>Loads the keys once, on first use.</summary>
    public Task EnsureLoadedAsync(CancellationToken ct = default) => _loaded ? Task.CompletedTask : ReloadAsync(ct);

    /// <summary>Picks a key for a call. Null when no key can serve it (none stored, all blocked or tripped, or a
    /// background call with no account group above the daily reserve).</summary>
    public async Task<ApiKeyLease?> AcquireAsync(
        string resourceKey,
        CallPriority priority,
        int interactiveDailyReserve,
        CancellationToken ct,
        int maxConcurrentPerKey = int.MaxValue,
        int minuteSharePercent = 100,
        RequestCost? cost = null
    )
    {
        await EnsureLoadedAsync(ct).ConfigureAwait(false);
        var now = _time.GetUtcNow();
        var kind = KindOf(resourceKey);
        var candidates = Selectable(_entries).Where(e => !e.RefusedKinds.ContainsKey(kind)).ToList();
        if (candidates.Count == 0)
            return null;
        IEnumerable<Entry> ordered = candidates
            .OrderByDescending(e => AccountRoom(e.Governor, now))
            .ThenBy(e => e.Record.Id);
        QuotaGovernor? freeFor = null;
        if (
            _sticky.TryGetValue(resourceKey, out var s)
            && s.Until > now
            && _entries.FirstOrDefault(e => e.Record.Id == s.KeyId) is { } sticky
        )
        {
            if (candidates.Contains(sticky))
                ordered = ordered.Prepend(sticky);
            if (s.UpdateQueued)
                freeFor = sticky.Governor; // the account that asked for the update gets it free
        }
        // Any other account would charge the whole list again for that second look, so background work waits for the one that asked,
        // also while it is blocked.
        if (freeFor is not null && priority == CallPriority.Background && cost?.Requests > 1)
            ordered = ordered.Where(e => ReferenceEquals(e.Governor, freeFor));

        foreach (var e in ordered)
        {
            var free = ReferenceEquals(e.Governor, freeFor);
            var price = free ? RequestCost.One : cost ?? RequestCost.One;
            if (priority == CallPriority.Background && AccountRoom(e.Governor, now) - Math.Max(1, price.Requests) < interactiveDailyReserve)
                continue;
            if (!e.Breaker.TryAcquire())
                continue; // consumes the half-open trial only for the key actually used
            var group = e.Record.AccountGroup;
            long? reservation;
            lock (_gate)
            {
                reservation = maxConcurrentPerKey != int.MaxValue
                    && _activeKeyByReservation.Values.Count(id => id == e.Record.Id) >= maxConcurrentPerKey
                    ? null
                    // A caller's share of the minute is for what it pays for. Its paid calls may keep that share full, and a second
                    // look held back by it would not go out before it stops being free.
                    : e.Governor.TryReserve(priority, int.MaxValue, free ? 100 : minuteSharePercent, interactiveDailyReserve, price);
                if (reservation is { } id)
                    _activeKeyByReservation[(group, id)] = e.Record.Id;
            }
            if (reservation is null)
            {
                e.Breaker.AbortTrial();
                continue;
            }
            Remember(resourceKey, e.Record.Id, now);
            return e.Lease with { ReservationId = reservation.Value, FreeUntil = free ? s.Until : null };
        }

        return null;
    }

    /// <summary>The lease for a key without any accounting, or null when it is not in the pool.</summary>
    public ApiKeyLease? LeaseOf(int keyId) => _entries.FirstOrDefault(e => e.Record.Id == keyId)?.Lease;

    /// <summary>A lease for the first key in the pool whatever its state, for the admin's usage view. No accounting.</summary>
    public ApiKeyLease? FirstLease() => _entries.FirstOrDefault()?.Lease;

    /// <summary>All configured usable keys for free /usage reads, including keys whose paid quota is exhausted.</summary>
    public IReadOnlyList<ApiKeyLease> UsageLeases() => _entries.Select(e => e.Lease).ToArray();

    /// <summary>True when every usable key has been refused this kind of resource (a 403 such as <c>mighty_required</c>).</summary>
    public bool RefusedEverywhere(string resourceKey)
    {
        var kind = KindOf(resourceKey);
        var usable = Selectable(_entries);
        return usable.Count > 0 && usable.All(e => e.RefusedKinds.ContainsKey(kind));
    }

    /// <summary>
    /// Records the outcome of a call made with <paramref name="lease"/> for <paramref name="resourceKey"/>. With
    /// <paramref name="updateQueued"/> the same call is free once more within ten minutes.
    /// </summary>
    public void Report(
        ApiKeyLease lease,
        MightPulseStatus status,
        TimeSpan? retryAfter,
        string? resourceKey = null,
        string? errorCode = null,
        bool freeCall = false,
        bool updateQueued = false
    )
    {
        lock (_gate)
            _activeKeyByReservation.Remove((lease.AccountGroup, lease.ReservationId));
        lease.Governor.Complete(lease.ReservationId, freeCall);
        if (updateQueued && !freeCall && resourceKey is not null && _sticky.TryGetValue(resourceKey, out var asked) && asked.KeyId == lease.KeyId)
            _sticky.TryUpdate(resourceKey, asked with { UpdateQueued = true }, asked);
        // Refused, so the free second look was not used: the same account still owes it, no longer than before.
        if (status == MightPulseStatus.QuotaExhausted && lease.FreeUntil is { } until && resourceKey is not null
            && _sticky.TryGetValue(resourceKey, out var owed) && owed.KeyId == lease.KeyId)
            _sticky.TryUpdate(resourceKey, (lease.KeyId, until, true), owed);
        switch (status)
        {
            case MightPulseStatus.QuotaExhausted:
                // A Retry-After of 0 must still take the key out for a moment, or in-call failover could pick it again.
                lease.Governor.Block(retryAfter is { } ra ? (ra < MinBlock ? MinBlock : ra) : DefaultBlock);
                break;
            case MightPulseStatus.Forbidden:
                lease.Breaker.RecordSuccess();
                // The key works but may not use this endpoint (a free key on a Mighty-only one): skip it for this kind
                // only. Only a 401 means the key itself is bad.
                if (_entries.FirstOrDefault(e => e.Record.Id == lease.KeyId) is { } refused)
                {
                    refused.RefusedKinds[resourceKey is null ? "" : KindOf(resourceKey)] = 0;
                    // MightPulse says why: the key is on the free plan. Shown on the keys page.
                    if (errorCode == "mighty_required" && refused.Record.Mighty != false)
                        _ = RunQuietly(() => _store.SetTierAsync(lease.KeyId, false), "Recording a MightPulse key's plan failed");
                }
                break;
            case MightPulseStatus.Unauthorized:
                Remove(lease.KeyId);
                _ = RunQuietly(() => _store.MarkInvalidAsync(lease.KeyId), "Flagging a rejected MightPulse key failed");
                break;
            case MightPulseStatus.Unavailable:
                lease.Breaker.RecordFailure();
                break;
            default:
                lease.Breaker.RecordSuccess();
                Touch(lease.KeyId);
                break;
        }
        // A call started before a split/merge may finish after the key moved. Carry its headers and any 429 block
        // into the new group instead of allowing the edit to create fresh local allowance.
        if (_entries.FirstOrDefault(e => e.Record.Id == lease.KeyId) is { } current
            && !ReferenceEquals(current.Governor, lease.Governor))
        {
            current.Governor.MergeStateFrom(lease.Governor);
            if (freeCall)
                current.Governor.ReturnImportedFreeCall(lease.Governor, lease.ReservationId);
        }
    }

    public void Abort(ApiKeyLease lease)
    {
        lock (_gate)
            _activeKeyByReservation.Remove((lease.AccountGroup, lease.ReservationId));
        lease.Governor.Complete(lease.ReservationId);
        lease.Breaker.AbortTrial();
    }

    public IReadOnlyList<ApiKeyHealth> Snapshot() =>
        _entries
            .Select(e => new ApiKeyHealth(
                e.Record.Id,
                e.Record.Label,
                e.Record.Last4,
                e.Record.Enabled,
                e.Record.Invalid,
                e.Breaker.IsOpen,
                e.Governor.BlockedUntil,
                e.Governor.Latest,
                e.Record.AccountGroup,
                e.Record.AccountName
            ))
            .ToList();

    /// <summary>True when <see cref="AcquireAsync"/> would currently find a key (without consuming anything).</summary>
    public bool AnyAvailable(CallPriority p, int reserve)
    {
        var candidates = Selectable(_entries);
        return candidates.Count > 0 && (p != CallPriority.Background || candidates.Any(e => AccountRoom(e.Governor, _time.GetUtcNow()) > reserve));
    }

    /// <summary>
    /// True when a working key's account still has requests today for this caller, so a call refused now only waits for the minute
    /// to pass. False when there is no usable key, or only the visitors' daily reserve is left.
    /// </summary>
    public bool OnlyWaitsForTheMinute(string resourceKey, CallPriority p, int reserve) => HasRoomToday(resourceKey, p, reserve, resting: false);

    /// <summary>The same for a key that is resting after failures in a row: it is tried again within two minutes.</summary>
    public bool OnlyRests(string resourceKey, CallPriority p, int reserve) => HasRoomToday(resourceKey, p, reserve, resting: true);

    private bool HasRoomToday(string resourceKey, CallPriority p, int reserve, bool resting)
    {
        var kind = KindOf(resourceKey);
        return _entries.Any(e =>
            e is { Record: { Enabled: true, Invalid: false } }
            && e.Breaker.IsOpen == resting
            && !e.RefusedKinds.ContainsKey(kind)
            && e.Governor.HasRoomToday(p, reserve)
        );
    }

    private List<Entry> Selectable(Entry[] entries) =>
        entries
            .Where(e =>
                e is { Record: { Enabled: true, Invalid: false } } && e.Governor.CanSpend(CallPriority.Interactive, 0) && !e.Breaker.IsOpen
            )
            .ToList();

    private static long AccountRoom(QuotaGovernor governor, DateTimeOffset now)
    {
        var snapshot = governor.Latest;
        return snapshot?.ResetDay is { } reset && reset <= now
            ? snapshot.LimitDay ?? long.MaxValue
            : snapshot?.RemainingDay ?? long.MaxValue;
    }

    private void Remember(string resourceKey, int keyId, DateTimeOffset now)
    {
        _sticky[resourceKey] = (keyId, now + StickyFor, false); // a free follow-up is used once
        if (_sticky.Count <= StickyLimit)
            return;
        lock (_gate)
        {
            if (_sticky.Count <= StickyLimit)
                return;
            foreach (var (k, v) in _sticky)
                if (v.Until <= now)
                    _sticky.TryRemove(k, out _);
            if (_sticky.Count > StickyLimit)
                _sticky.Clear();
        }
    }

    private void Remove(int keyId)
    {
        lock (_gate)
            _entries = _entries.Where(e => e.Record.Id != keyId).ToArray();
    }

    private void Touch(int keyId)
    {
        var e = _entries.FirstOrDefault(x => x.Record.Id == keyId);
        if (e is null)
            return;
        var now = _time.GetUtcNow();
        lock (e)
        {
            if (now - e.LastTouch < TouchEvery)
                return; // last_used is only a hint; skip a database write per call
            e.LastTouch = now;
        }

        _ = RunQuietly(() => _store.TouchAsync(keyId, now.UtcDateTime), "Recording MightPulse key use failed");
    }

    private async Task RunQuietly(Func<Task> work, string message)
    {
        try
        {
            await work().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "{Message}", message);
        }
    }
}
