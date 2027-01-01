using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Test double for <see cref="IMightPulseClient"/>. Every method has a <see cref="Stub{T}"/> with a settable
/// <c>Result</c>, an optional FIFO <c>Enqueue</c> of one-off results, and call counters. Players can also be
/// set per id through <see cref="Players"/>. Anything not set returns NotFound.
/// </summary>
public sealed class FakeMightPulseClient : IMightPulseClient
{
    public sealed class Stub<T>
    {
        private readonly Queue<MightPulseResult<T>> _queue = new();

        /// <summary>Returned once the queue is empty. Default: NotFound.</summary>
        public MightPulseResult<T> Result { get; set; } = new(MightPulseStatus.NotFound);

        /// <summary>When set, every call (after counting) throws this instead of returning a result.</summary>
        public Exception? Throws { get; set; }

        /// <summary>When set, <see cref="NextAsync"/> waits for it after counting the call, so a test can hold the answer of an outside call.</summary>
        public Task? Gate { get; set; }

        /// <summary>Number of times the method was called.</summary>
        public int Calls { get; private set; }

        /// <summary>Priority passed on each call, in order.</summary>
        public List<CallPriority> Priorities { get; } = new();

        /// <summary>Shorthand for <c>Result = new(Ok, value)</c>.</summary>
        public Stub<T> Returns(T value)
        {
            Result = new(MightPulseStatus.Ok, value);
            return this;
        }

        /// <summary>Shorthand for <c>Result = new(status)</c>.</summary>
        public Stub<T> Returns(MightPulseStatus status)
        {
            Result = new(status);
            return this;
        }

        /// <summary>Queue a result consumed before <see cref="Result"/> (one per call).</summary>
        public Stub<T> Enqueue(MightPulseResult<T> r)
        {
            _queue.Enqueue(r);
            return this;
        }

        internal MightPulseResult<T> Next(CallPriority p)
        {
            Calls++;
            Priorities.Add(p);
            if (Throws is not null)
                throw Throws;
            return _queue.Count > 0 ? _queue.Dequeue() : Result;
        }

        internal async Task<MightPulseResult<T>> NextAsync(CallPriority p, CancellationToken ct)
        {
            var r = Next(p);
            if (Gate is { } gate)
                await gate.WaitAsync(ct);
            return r;
        }
    }

    public Stub<PlayerDto> Player { get; } = new();
    public Stub<PlayersBatchDto> PlayersBatch { get; } = new();
    public Stub<AllianceDto> Alliance { get; } = new();
    public Stub<AllianceMembersDto> AllianceMembers { get; } = new();
    public Stub<KingdomPage> Kingdoms { get; } = new();
    public Stub<KingdomDetailDto> Kingdom { get; } = new();
    public Stub<RanksDto> Ranks { get; } = new();
    public Stub<KingdomEventsDto> Events { get; } = new();
    public Stub<KvkDto> Kvk { get; } = new();
    public Stub<KvkScoresDto> KvkScores { get; } = new();
    public Stub<KvkMatchupsDto> KvkMatchups { get; } = new();
    public Stub<UsageDto> Usage { get; } = new();
    public Stub<TransferIndexDto> TransferIndex { get; } = new();
    public Stub<TransferGroupDto> TransferGroup { get; } = new();
    public Stub<KingdomTransfersDto> KingdomTransfers { get; } = new();

    /// <summary>Arguments of every GetTransferGroupAsync call, in order.</summary>
    public List<(string Month, int Group)> TransferGroupRequests { get; } = new();

    /// <summary>Arguments of every GetKingdomTransfersAsync call, in order.</summary>
    public List<(int Kid, string Month)> KingdomTransfersRequests { get; } = new();

    /// <summary>Per-id override for GetPlayerAsync (checked before <see cref="Player"/>): <c>Players["123"] = result</c>.</summary>
    public Dictionary<string, MightPulseResult<PlayerDto>> Players { get; } = new();

    /// <summary>Arguments of the most recent GetPlayerAsync call.</summary>
    public (string Id, PlayerIncludes Include)? LastPlayerRequest { get; private set; }

    /// <summary>Arguments of the most recent GetPlayersAsync call.</summary>
    public (IReadOnlyList<string> Ids, PlayerIncludes Include)? LastBatchRequest { get; private set; }

    /// <summary>Arguments of every GetAllianceAsync call, in order.</summary>
    public List<(int Kid, string Tag, AllianceIncludes Include)> AllianceRequests { get; } = new();

    /// <summary>Arguments of every GetKingdomsAsync call, in order.</summary>
    public List<(int Page, int Size)> KingdomsRequests { get; } = new();

    /// <summary>Arguments of every GetKingdomAsync call, in order.</summary>
    public List<(int Kid, bool IncludeBoards)> KingdomRequests { get; } = new();

    /// <summary>Arguments of every GetRanksAsync call, in order.</summary>
    public List<(int Kid, string Board, int Limit)> RanksRequests { get; } = new();

    /// <summary>Total calls across all methods.</summary>
    public int TotalCalls =>
        Player.Calls
        + PlayersBatch.Calls
        + Alliance.Calls
        + AllianceMembers.Calls
        + Kingdoms.Calls
        + Kingdom.Calls
        + Ranks.Calls
        + Events.Calls
        + Kvk.Calls
        + KvkScores.Calls
        + KvkMatchups.Calls
        + Usage.Calls
        + TransferIndex.Calls
        + TransferGroup.Calls
        + KingdomTransfers.Calls;

    /// <summary>When set, GetPlayerAsync waits for it after counting the call, so a test can hold several calls in flight.</summary>
    public Task? PlayerGate { get; set; }

    public async Task<MightPulseResult<PlayerDto>> GetPlayerAsync(
        string id,
        PlayerIncludes include = PlayerIncludes.Base,
        PlayerIdType idType = PlayerIdType.GovernorId,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        LastPlayerRequest = (id, include);
        var r = Player.Next(priority);
        if (PlayerGate is { } gate)
            await gate.WaitAsync(ct);
        return Players.TryGetValue(id, out var byId) ? byId : r;
    }

    public Task<MightPulseResult<PlayersBatchDto>> GetPlayersAsync(
        IReadOnlyList<string> ids,
        PlayerIncludes include = PlayerIncludes.Base,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        if (ids.Count > 50)
            throw new ArgumentException("At most 50 ids per request.", nameof(ids));
        LastBatchRequest = (ids.ToArray(), include);
        return Task.FromResult(PlayersBatch.Next(priority));
    }

    public Task<MightPulseResult<AllianceDto>> GetAllianceAsync(
        int kid,
        string tag,
        AllianceIncludes include = AllianceIncludes.Info | AllianceIncludes.Roster,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        AllianceRequests.Add((kid, tag, include));
        return Task.FromResult(Alliance.Next(priority));
    }

    public Task<MightPulseResult<AllianceMembersDto>> GetAllianceMembersAsync(
        int kid,
        string tag,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => AllianceMembers.NextAsync(priority, ct);

    public Task<MightPulseResult<KingdomPage>> GetKingdomsAsync(
        int page = 1,
        int size = 24,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        KingdomsRequests.Add((page, size));
        return Task.FromResult(Kingdoms.Next(priority));
    }

    public Task<MightPulseResult<KingdomDetailDto>> GetKingdomAsync(
        int kid,
        bool includeBoards = false,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        KingdomRequests.Add((kid, includeBoards));
        return Kingdom.NextAsync(priority, ct);
    }

    public Task<MightPulseResult<RanksDto>> GetRanksAsync(
        int kid,
        string board,
        int limit = 100,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        RanksRequests.Add((kid, board, limit));
        return Ranks.NextAsync(priority, ct);
    }

    public Task<MightPulseResult<KingdomEventsDto>> GetEventsAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Task.FromResult(Events.Next(priority));

    public Task<MightPulseResult<KvkDto>> GetKvkAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Kvk.NextAsync(priority, ct);

    public Task<MightPulseResult<KvkScoresDto>> GetKvkScoresAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => KvkScores.NextAsync(priority, ct);

    public Task<MightPulseResult<KvkMatchupsDto>> GetKvkMatchupsAsync(
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => Task.FromResult(KvkMatchups.Next(priority));

    public Task<MightPulseResult<TransferIndexDto>> GetTransfersAsync(
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    ) => TransferIndex.NextAsync(priority, ct);

    public Task<MightPulseResult<TransferGroupDto>> GetTransferGroupAsync(
        string month,
        int group,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        TransferGroupRequests.Add((month, group));
        return TransferGroup.NextAsync(priority, ct);
    }

    public Task<MightPulseResult<KingdomTransfersDto>> GetKingdomTransfersAsync(
        int kid,
        string month,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    )
    {
        KingdomTransfersRequests.Add((kid, month));
        return KingdomTransfers.NextAsync(priority, ct);
    }

    /// <summary>When set, GetUsageAsync waits for it after counting the call. A gate that never opens models an outside service that never answers.</summary>
    public Task? UsageGate { get; set; }

    public async Task<MightPulseResult<UsageDto>> GetUsageAsync(CancellationToken ct = default)
    {
        var r = Usage.Next(CallPriority.Interactive);
        if (UsageGate is { } gate)
            await gate.WaitAsync(ct);
        return r;
    }
}
