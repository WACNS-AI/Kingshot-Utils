using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.MightPulse;

public interface IMightPulseClient
{
    Task<MightPulseResult<PlayerDto>> GetPlayerAsync(
        string id,
        PlayerIncludes include = PlayerIncludes.Base,
        PlayerIdType idType = PlayerIdType.GovernorId,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    /// <summary>Throws <see cref="ArgumentException"/> for more than 50 ids.</summary>
    Task<MightPulseResult<PlayersBatchDto>> GetPlayersAsync(
        IReadOnlyList<string> ids,
        PlayerIncludes include = PlayerIncludes.Base,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    Task<MightPulseResult<AllianceDto>> GetAllianceAsync(
        int kid,
        string tag,
        AllianceIncludes include = AllianceIncludes.Info | AllianceIncludes.Roster,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    /// <summary>An alliance with every member's full details (include=info,members_full) in one call. MightPulse bills one request per member and the rest of the account's minute.</summary>
    Task<MightPulseResult<AllianceMembersDto>> GetAllianceMembersAsync(
        int kid,
        string tag,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    Task<MightPulseResult<KingdomPage>> GetKingdomsAsync(
        int page = 1,
        int size = 24,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    /// <summary>With <paramref name="includeBoards"/> the boards array is populated.</summary>
    Task<MightPulseResult<KingdomDetailDto>> GetKingdomAsync(
        int kid,
        bool includeBoards = false,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    Task<MightPulseResult<RanksDto>> GetRanksAsync(
        int kid,
        string board,
        int limit = 100,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    Task<MightPulseResult<KingdomEventsDto>> GetEventsAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    Task<MightPulseResult<KvkDto>> GetKvkAsync(int kid, CallPriority priority = CallPriority.Interactive, CancellationToken ct = default);

    Task<MightPulseResult<KvkScoresDto>> GetKvkScoresAsync(
        int kid,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    Task<MightPulseResult<KvkMatchupsDto>> GetKvkMatchupsAsync(
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    /// <summary>The recorded transfers with their groups.</summary>
    Task<MightPulseResult<TransferIndexDto>> GetTransfersAsync(CallPriority priority = CallPriority.Interactive, CancellationToken ct = default);

    /// <summary>Everyone who moved in one group of a transfer. <paramref name="month"/> is <c>yyyy-MM</c>.</summary>
    Task<MightPulseResult<TransferGroupDto>> GetTransferGroupAsync(
        string month,
        int group,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    /// <summary>Who moved into and out of one kingdom in a transfer. <paramref name="month"/> is <c>yyyy-MM</c>.</summary>
    Task<MightPulseResult<KingdomTransfersDto>> GetKingdomTransfersAsync(
        int kid,
        string month,
        CallPriority priority = CallPriority.Interactive,
        CancellationToken ct = default
    );

    Task<MightPulseResult<UsageDto>> GetUsageAsync(CancellationToken ct = default);
}
