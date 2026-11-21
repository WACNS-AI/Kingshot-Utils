using System.Net;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.GiftCodes.Redeem;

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
    long Problems
);

public interface IRedeemExits
{
    /// <summary>The exits the owner's settings give: every proxy, and the server's own connection when it is on (or when there is no proxy).</summary>
    IReadOnlyList<RedeemExit> All(SiteSettings s);

    /// <summary>Waits for the next exit's turn (round robin over the exits not cooling down). Null when every exit is cooling down.</summary>
    Task<RedeemExit?> NextAsync(SiteSettings s, CancellationToken ct);

    /// <summary>When the first cooling exit is ready again; null when one is ready now.</summary>
    DateTime? ReadyAtUtc(SiteSettings s);

    void CoolDown(RedeemExit via, DateTime untilUtc);

    void Record(RedeemExit via, RedeemAnswer answer);

    /// <summary>The owner resumed runs: every exit may be tried again.</summary>
    void ClearCoolDowns();

    IReadOnlyList<ExitStatus> Status(SiteSettings s);
}

/// <summary>
/// The owner's proxies (stored encrypted in <see cref="SiteSettings.GiftRedeemProxiesProtected"/>) and the direct
/// connection, each with its own connection pool, pace and cool-down. Rebuilt when the settings change.
/// </summary>
public sealed class RedeemExits(ISecretProtector protector, IRedeemPacer pacer, TimeProvider time, ILogger<RedeemExits>? logger = null)
    : IRedeemExits,
        IDisposable
{
    /// <summary>Connections to a proxy are renewed this often, so a rotating proxy hands out fresh addresses.</summary>
    public static readonly TimeSpan PooledConnectionLifetime = TimeSpan.FromMinutes(2);

    private sealed class State
    {
        public DateTime? CoolingUntil;
        public string? LastMessage;
        public DateTime? LastUtc;
        public long Calls;
        public long Problems;
    }

    private readonly Lock _gate = new();
    private readonly Dictionary<string, State> _state = new(StringComparer.Ordinal);
    private readonly List<HttpMessageInvoker> _retired = [];
    private (string? Protected, bool UseDirect) _builtFor = ("\0", false);
    private IReadOnlyList<RedeemExit> _exits = [RedeemExit.Direct];
    private int _next;

    private DateTime Now => time.GetUtcNow().UtcDateTime;

    /// <summary>The owner's proxy list as stored; empty when none or when it cannot be decrypted.</summary>
    public static List<RedeemProxy> StoredProxies(ISecretProtector protector, SiteSettings s) =>
        s.GiftRedeemProxiesProtected is { } p && protector.Unprotect(SecretPurposes.GiftRedeemProxies, p) is { } text
            ? RedeemProxy.ParseList(text).Proxies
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
                exits.Add(new RedeemExit($"proxy:{i}:{p.Label}:{p.User}", p.Label, new HttpMessageInvoker(handler, disposeHandler: true)));
            }

            // Requests in flight keep their old clients; they are let go with this object.
            _retired.AddRange(_exits.Where(e => e.Client is not null).Select(e => e.Client!));
            _exits = exits;
            _builtFor = (s.GiftRedeemProxiesProtected, s.GiftRedeemUseDirect);
            _next = 0;
            return _exits;
        }
    }

    public async Task<RedeemExit?> NextAsync(SiteSettings s, CancellationToken ct)
    {
        var all = All(s);
        RedeemExit? exit = null;
        lock (_gate)
        {
            var now = Now;
            for (var i = 0; i < all.Count && exit is null; i++)
            {
                var candidate = all[(_next + i) % all.Count];
                if (!_state.TryGetValue(candidate.Key, out var st) || st.CoolingUntil is not { } until || until <= now)
                {
                    exit = candidate;
                    _next = (_next + i + 1) % all.Count;
                }
            }
        }

        if (exit is null)
            return null;
        await pacer.WaitTurnAsync(exit.Key, s.GiftRedeemPerMinute, ct).ConfigureAwait(false);
        return exit;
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

    public void CoolDown(RedeemExit via, DateTime untilUtc)
    {
        lock (_gate)
            StateOf(via).CoolingUntil = untilUtc;
    }

    public void Record(RedeemExit via, RedeemAnswer answer)
    {
        lock (_gate)
        {
            var st = StateOf(via);
            st.Calls++;
            if (answer.Outcome is RedeemOutcome.RateLimited || answer.ExitProblem)
                st.Problems++;
            st.LastMessage = answer.Message;
            st.LastUtc = Now;
        }
    }

    public void ClearCoolDowns()
    {
        lock (_gate)
            foreach (var st in _state.Values)
                st.CoolingUntil = null;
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
                        st?.Problems ?? 0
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
            foreach (var c in _retired.Concat(_exits.Where(e => e.Client is not null).Select(e => e.Client!)))
                c.Dispose();
            _retired.Clear();
        }
    }
}
