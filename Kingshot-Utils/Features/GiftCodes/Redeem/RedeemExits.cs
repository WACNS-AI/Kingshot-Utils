using System.Net;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.GiftCodes.Redeem;

/// <summary>
/// One way out to the game's service: the server's own connection (<see cref="Client"/> null: the named HttpClient) or
/// one of the owner's proxies. Each exit is paced on its own, and a slow-down answer cools only the exit that got it.
/// </summary>
public sealed record RedeemExit(string Key, string Label, HttpMessageInvoker? Client)
{
    public static readonly RedeemExit Direct = new("direct", "direct", null);

    public bool IsProxy => Client is not null;
}

/// <summary>What the admin page shows about one exit. Kept in memory on each node; a restart clears it.</summary>
public sealed record ExitStatus(
    string Label,
    bool IsProxy,
    DateTime? CoolingUntilUtc,
    string? LastMessage,
    DateTime? LastUtc,
    long Calls,
    long Problems,
    int ConsecutiveProblems
);

public interface IRedeemExits
{
    /// <summary>The exits the owner's settings give: every proxy, and the server's own connection when it is on (or when there is no proxy).</summary>
    IReadOnlyList<RedeemExit> All(SiteSettings s);

    /// <summary>
    /// Waits for a free exit and its pace turn: among exits neither cooling nor in use, the one with the fewest consecutive
    /// problems (round robin among equals). Null at once when every exit is cooling down; waits when the only ones left
    /// are in use. The caller must <see cref="Release"/> the exit when its call is done.
    /// </summary>
    Task<RedeemExit?> NextAsync(SiteSettings s, CancellationToken ct);

    /// <summary>The call on this exit is done: it may be handed out again. Releasing an exit not in use does nothing.</summary>
    void Release(RedeemExit via);

    /// <summary>When the first cooling exit is ready again; null when one is ready now.</summary>
    DateTime? ReadyAtUtc(SiteSettings s);

    /// <summary>Rests the exit: the retry delay doubled for each consecutive problem, up to the owner's longest rest.</summary>
    void CoolDown(RedeemExit via, SiteSettings s);

    void Record(RedeemExit via, RedeemAnswer answer, TimeSpan duration);

    /// <summary>The owner resumed runs: every exit may be tried again.</summary>
    void ClearCoolDowns();

    IReadOnlyList<ExitStatus> Status(SiteSettings s);

    /// <summary>Exits not cooling down now (ones in use count as ready).</summary>
    int ReadyCount(SiteSettings s);

    /// <summary>Moving average of the seconds a call took, over all exits; null until the first call is recorded.</summary>
    double? AverageCallSeconds();
}

/// <summary>
/// The owner's proxies (stored encrypted in <see cref="SiteSettings.GiftRedeemProxiesProtected"/>) and the direct
/// connection, each with its own connection pool, pace and cool-down. Rebuilt when the settings change.
/// </summary>
public sealed class RedeemExits(
    ISecretProtector protector,
    IRedeemPacer pacer,
    TimeProvider time,
    ILogger<RedeemExits>? logger = null,
    Kingshot_Utils.Staging.StagingMode? staging = null
)
    : IRedeemExits,
        IDisposable
{
    /// <summary>Connections to a proxy are renewed this often, so a rotating proxy hands out fresh addresses.</summary>
    public static readonly TimeSpan PooledConnectionLifetime = TimeSpan.FromMinutes(2);

    /// <summary>A retired exit's connections stay open this long, so calls that were already in flight can finish.</summary>
    public static readonly TimeSpan RetiredDisposeAfter = TimeSpan.FromMinutes(5);

    private sealed class State
    {
        public DateTime? CoolingUntil;
        public string? LastMessage;
        public DateTime? LastUtc;
        public long Calls;
        public long Problems;
        public int ConsecutiveProblems;
        public bool Busy;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, State> _state = new(StringComparer.Ordinal);
    private readonly List<(HttpMessageInvoker Client, DateTime RetiredUtc)> _retired = [];
    private (string? Protected, bool UseDirect) _builtFor = ("\0", false);
    private IReadOnlyList<RedeemExit> _exits = [RedeemExit.Direct];
    private int _next;
    private double? _avgSeconds;
    private TaskCompletionSource _freed = NewSignal();

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>The owner's proxy list as stored; empty when none or when it cannot be decrypted.</summary>
    public static List<RedeemProxy> StoredProxies(ISecretProtector protector, SiteSettings s) =>
        s.GiftRedeemProxiesProtected is { } p && protector.Unprotect(SecretPurposes.GiftRedeemProxies, p) is { } text
            ? RedeemProxy.ParseStoredList(text)
            : [];

    public IReadOnlyList<RedeemExit> All(SiteSettings s)
    {
        lock (_gate)
        {
            if (_builtFor == (s.GiftRedeemProxiesProtected, s.GiftRedeemUseDirect))
                return _exits;

            var proxies = StoredProxies(protector, s);
            if (s.GiftRedeemProxiesProtected is not null && proxies.Count == 0)
                logger?.LogWarning("The stored gift-redeem proxy list could not be read; redeeming over the direct connection");
            var exits = new List<RedeemExit>();
            if (s.GiftRedeemUseDirect || proxies.Count == 0)
                exits.Add(RedeemExit.Direct);
            for (var i = 0; i < proxies.Count; i++)
            {
                var p = proxies[i];
                var handler = new SocketsHttpHandler
                {
                    Proxy = p.ToWebProxy(),
                    UseProxy = true,
                    PooledConnectionLifetime = PooledConnectionLifetime,
                    ConnectTimeout = TimeSpan.FromSeconds(15),
                    AutomaticDecompression = DecompressionMethods.All,
                };
                // Two entries for the same host and port with different users are different exits.
                exits.Add(new RedeemExit($"proxy:{i}:{p.Label}:{p.User}", p.Label, new HttpMessageInvoker(Kingshot_Utils.Staging.StagingOutboundGuard.Wrap(handler, staging), disposeHandler: true)));
            }

            // Requests in flight keep their old clients; each is disposed once it has been retired for a while.
            var now = Now;
            _retired.RemoveAll(r =>
            {
                if (now - r.RetiredUtc < RetiredDisposeAfter)
                    return false;
                r.Client.Dispose();
                return true;
            });
            _retired.AddRange(_exits.Where(e => e.Client is not null).Select(e => (e.Client!, now)));
            _exits = exits;
            _builtFor = (s.GiftRedeemProxiesProtected, s.GiftRedeemUseDirect);
            _next = 0;
            return _exits;
        }
    }

    public async Task<RedeemExit?> NextAsync(SiteSettings s, CancellationToken ct)
    {
        RedeemExit exit;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            Task freed;
            var all = All(s);
            lock (_gate)
            {
                var now = Now;
                var best = -1;
                var bestProblems = int.MaxValue;
                var someBusy = false;
                for (var i = 0; i < all.Count; i++)
                {
                    var idx = (_next + i) % all.Count;
                    _state.TryGetValue(all[idx].Key, out var st);
                    if (st?.CoolingUntil is { } until && until > now)
                        continue;
                    if (st is { Busy: true })
                    {
                        someBusy = true;
                        continue;
                    }

                    var problems = st?.ConsecutiveProblems ?? 0;
                    if (problems < bestProblems)
                    {
                        best = idx;
                        bestProblems = problems;
                    }
                }

                if (best >= 0)
                {
                    exit = all[best];
                    StateOf(exit).Busy = true;
                    _next = (best + 1) % all.Count;
                    break;
                }

                if (!someBusy)
                    return null;
                freed = _freed.Task;
            }

            await freed.WaitAsync(ct).ConfigureAwait(false);
        }

        try
        {
            await pacer.WaitTurnAsync(exit.Key, s.GiftRedeemPerMinute, ct).ConfigureAwait(false);
        }
        catch
        {
            Release(exit);
            throw;
        }

        return exit;
    }

    public void Release(RedeemExit via)
    {
        lock (_gate)
        {
            if (_state.TryGetValue(via.Key, out var st) && st.Busy)
            {
                st.Busy = false;
                WakeWaiters();
            }
        }
    }

    /// <summary>Callers hold <c>_gate</c>.</summary>
    private void WakeWaiters()
    {
        var old = _freed;
        _freed = NewSignal();
        old.TrySetResult();
    }

    public DateTime? ReadyAtUtc(SiteSettings s)
    {
        var all = All(s);
        lock (_gate)
        {
            var now = Now;
            DateTime? first = null;
            foreach (var e in all)
            {
                if (!_state.TryGetValue(e.Key, out var st) || st.CoolingUntil is not { } until || until <= now)
                    return null;
                if (first is null || until < first)
                    first = until;
            }

            return first;
        }
    }

    public void CoolDown(RedeemExit via, SiteSettings s)
    {
        lock (_gate)
        {
            var st = StateOf(via);
            var exponent = Math.Min(Math.Max(st.ConsecutiveProblems, 1) - 1, 20);
            var baseMinutes = Math.Clamp(s.GiftRedeemRetryDelayMinutes, 1, 1440);
            var rest = Math.Min(baseMinutes * (1L << exponent), RedeemLimits.MaxRest(s).TotalMinutes);
            st.CoolingUntil = Now + TimeSpan.FromMinutes(rest);
            WakeWaiters();
        }
    }

    public void Record(RedeemExit via, RedeemAnswer answer, TimeSpan duration)
    {
        lock (_gate)
        {
            var st = StateOf(via);
            st.Calls++;
            if (answer.Outcome is RedeemOutcome.RateLimited || answer.ExitProblem)
            {
                st.Problems++;
                st.ConsecutiveProblems++;
            }
            else
                st.ConsecutiveProblems = 0;
            st.LastMessage = answer.Message;
            st.LastUtc = Now;
            const double Alpha = 0.2;
            _avgSeconds = _avgSeconds is { } avg ? avg + Alpha * (duration.TotalSeconds - avg) : duration.TotalSeconds;
        }
    }

    public void ClearCoolDowns()
    {
        lock (_gate)
        {
            foreach (var st in _state.Values)
            {
                st.CoolingUntil = null;
                st.ConsecutiveProblems = 0;
            }

            WakeWaiters();
        }
    }

    public int ReadyCount(SiteSettings s)
    {
        var all = All(s);
        lock (_gate)
        {
            var now = Now;
            return all.Count(e => !_state.TryGetValue(e.Key, out var st) || st.CoolingUntil is not { } until || until <= now);
        }
    }

    public double? AverageCallSeconds()
    {
        lock (_gate)
            return _avgSeconds;
    }

    public IReadOnlyList<ExitStatus> Status(SiteSettings s)
    {
        var all = All(s);
        lock (_gate)
        {
            var now = Now;
            return all.Select(e =>
                {
                    _state.TryGetValue(e.Key, out var st);
                    return new ExitStatus(
                        e.Label,
                        e.IsProxy,
                        st?.CoolingUntil is { } u && u > now ? u : null,
                        st?.LastMessage,
                        st?.LastUtc,
                        st?.Calls ?? 0,
                        st?.Problems ?? 0,
                        st?.ConsecutiveProblems ?? 0
                    );
                })
                .ToList();
        }
    }

    private State StateOf(RedeemExit exit)
    {
        if (!_state.TryGetValue(exit.Key, out var st))
            _state[exit.Key] = st = new State();
        return st;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var c in _retired.Select(r => r.Client).Concat(_exits.Where(e => e.Client is not null).Select(e => e.Client!)))
                c.Dispose();
            _retired.Clear();
        }
    }
}
