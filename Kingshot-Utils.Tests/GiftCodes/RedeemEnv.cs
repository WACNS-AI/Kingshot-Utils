using Kingshot_Utils.Data;
using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.GiftCodes.Redeem;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.GiftCodes;

/// <summary>Answers like the game's gift-code service from a script; never touches the network.</summary>
public sealed class FakeRedeemer : IGiftCodeRedeemer
{
    public List<(string Fid, int Kid, string Code)> Calls { get; } = [];

    /// <summary>The exit (direct or proxy label) each call went out over, in call order.</summary>
    public List<string> Exits { get; } = [];
    public Queue<RedeemAnswer> Script { get; } = new();
    public RedeemAnswer Default { get; set; } = new(RedeemOutcome.Success, "SUCCESS");

    /// <summary>Runs after each call is recorded, before it answers (to change state mid-run in a test).</summary>
    public Func<Task>? OnCall { get; set; }

    /// <summary>Highest number of calls in flight at once.</summary>
    public int MaxConcurrent { get; private set; }

    /// <summary>Highest number of calls in flight at once for one governor.</summary>
    public int MaxConcurrentPerGovernor { get; private set; }

    /// <summary>Called with the governor id after the call is recorded, before it answers (a gate to hold calls in flight).</summary>
    public Func<string, Task>? Hold { get; set; }

    /// <summary>When it returns an answer for a governor id, that answer is used instead of the script.</summary>
    public Func<string, RedeemAnswer?>? AnswerFor { get; set; }

    private int _inFlight;
    private readonly Dictionary<string, int> _perGovernor = [];

    public async Task<RedeemAnswer> RedeemAsync(string fid, int kid, string code, RedeemExit via, CancellationToken ct)
    {
        RedeemAnswer answer;
        lock (Calls)
        {
            Calls.Add((fid, kid, code));
            Exits.Add(via.Label);
            answer = AnswerFor?.Invoke(fid) ?? (Script.Count > 0 ? Script.Dequeue() : Default);
            _inFlight++;
            MaxConcurrent = Math.Max(MaxConcurrent, _inFlight);
            var n = _perGovernor.GetValueOrDefault(fid) + 1;
            _perGovernor[fid] = n;
            MaxConcurrentPerGovernor = Math.Max(MaxConcurrentPerGovernor, n);
        }

        try
        {
            if (OnCall is { } onCall)
                await onCall();
            if (Hold is { } hold)
                await hold(fid);
        }
        finally
        {
            lock (Calls)
            {
                _inFlight--;
                _perGovernor[fid]--;
            }
        }

        return answer;
    }
}

/// <summary>Proxy checks from a script: every proxy works unless its label is in <see cref="Dead"/>. Never touches the network.</summary>
public sealed class FakeProxyChecker(TimeProvider time) : IRedeemProxyChecker
{
    public HashSet<string> Dead { get; } = [];
    public List<string> Checked { get; } = [];

    /// <summary>When set, every check waits for it (or for the run to be stopped) before answering.</summary>
    public Task? Hold { get; set; }

    /// <summary>Checks answered so far.</summary>
    public int Answered
    {
        get
        {
            lock (Checked)
                return Checked.Count;
        }
    }

    /// <summary>When set, runs for each check before it answers (a test can hold one check until others have answered).</summary>
    public Func<string, CancellationToken, Task>? BeforeAnswer { get; set; }

    public async Task<GiftProxyCheck> CheckAsync(RedeemProxy proxy, string url, TimeSpan timeout, CancellationToken ct)
    {
        if (Hold is { } hold)
            await hold.WaitAsync(ct);
        if (BeforeAnswer is { } before)
            await before(proxy.Label, ct);
        lock (Checked)
            Checked.Add(proxy.Label);
        var ok = !Dead.Contains(proxy.Label);
        return new GiftProxyCheck(proxy.Id, ok, ok ? "HTTP 200" : "Connection refused", ok ? 120 : null, time.GetUtcNow().UtcDateTime);
    }
}

/// <summary>No waiting between calls in tests.</summary>
public sealed class NoWaitPacer : IRedeemPacer
{
    public Task WaitTurnAsync(string exitKey, int perMinute, CancellationToken ct) => Task.CompletedTask;
}

/// <summary>A site with jobs off, a fake game service, a fake MightPulse and a controllable clock.</summary>
public sealed class RedeemEnv : IDisposable
{
    public static readonly DateTimeOffset T0 = new(2026, 11, 15, 10, 0, 0, TimeSpan.Zero);

    public FakeRedeemer Game { get; } = new();
    public FakeMightPulseClient MightPulse { get; } = new();
    public FakeTimeProvider Clock { get; } = new(T0);
    public RoutingHttpHandler Web { get; } = new();
    public FakeProxyChecker ProxyCheck { get; }
    public SiteFactory Site { get; }

    public RedeemEnv()
    {
        ProxyCheck = new FakeProxyChecker(Clock);
        Site = TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .WithConfig("Jobs:Enabled", "false")
            .ConfigureTestServices(s =>
            {
                s.AddSingleton<TimeProvider>(Clock);
                s.AddSingleton<IGiftCodeRedeemer>(Game);
                s.AddSingleton<IRedeemPacer, NoWaitPacer>();
                s.AddSingleton<IRedeemProxyChecker>(ProxyCheck);
                s.AddSingleton<IMightPulseClient>(MightPulse);
                s.AddHttpClient(Kingshot_Utils.Security.RecaptchaValidator.ClientName).ConfigurePrimaryHttpMessageHandler(() => Web);
                s.AddHttpClient(RedeemProxySources.ClientName).ConfigurePrimaryHttpMessageHandler(() => Web);
            });
        _ = Site.Server;
    }

    public T Get<T>()
        where T : notnull => Site.Services.GetRequiredService<T>();

    public GiftCodeStore Codes => Get<GiftCodeStore>();
    public GiftRedeemService Queue => Get<GiftRedeemService>();
    public GiftCodePlayers Players => Get<GiftCodePlayers>();
    public IMySqlDb Db => Get<IMySqlDb>();

    public GiftCodeRedeemJob NewJob(Kingshot_Utils.Jobs.JobStatus? status = null) =>
        new(Queue, Get<IRedeemExits>(), Get<ISiteSettingsService>(), Clock, jobStatus: status);

    public GiftCodeRosterSync NewRosterSync(Kingshot_Utils.Jobs.JobStatus? status = null) =>
        new(Players, Queue, Get<ISiteSettingsService>(), Clock, jobStatus: status);

    public async Task Configure(Func<SiteSettings, SiteSettings> change)
    {
        var settings = Get<ISiteSettingsService>();
        await settings.SaveAsync(change(await settings.GetAsync()));
    }

    /// <summary>MightPulse knows this player in kingdom <paramref name="kid"/> and alliance <paramref name="tag"/>.</summary>
    public void KnowPlayer(string governorId, long kid = 1241, string? tag = "NAM", string name = "Hero") =>
        MightPulse.Player.Returns(
            new PlayerDto
            {
                GovernorId = long.Parse(governorId),
                Player = new PlayerBaseDto
                {
                    GovernorId = long.Parse(governorId),
                    NickName = name,
                    Kid = kid,
                    Alliance = tag is null ? null : new PlayerAllianceDto { Abbr = tag },
                },
            }
        );

    /// <summary>A signed-in player whose account has <paramref name="governorId"/> linked ("Your player").</summary>
    public async Task<UserSession> PlayerAsync(string governorId, string key = "gift-player")
    {
        var session = await UserSession.SignedInAsync(Site, SignInFlowTests.Id("Google", key, name: "Gift " + key));
        Assert.Equal(
            Kingshot_Utils.Features.Accounts.GovernorLinkResult.Linked,
            await Get<Kingshot_Utils.Features.Accounts.GovernorLinkStore>().LinkAsync(session.UserId!.Value, governorId)
        );
        return session;
    }

    public async Task<long> PublishAsync(string code)
    {
        await Codes.AddByOwnerAsync(code, null);
        return (await Codes.FindAsync(code))!.Id;
    }

    public async Task<string?> StatusAsync(long codeId, string governorId) =>
        await Db.ExecuteScalarAsync<string>(
            "SELECT status FROM gift_code_redemptions WHERE code_id = @codeId AND governor_id = @governorId",
            new { codeId, governorId }
        );

    public void Dispose() => Site.Dispose();
}
