using Kingshot_Utils.Data;

namespace Kingshot_Utils.Features.Kvk.Dossier;

/// <summary>One tracked player's latest town-centre level in a kingdom (from <c>player_snapshots</c>).</summary>
public sealed record TrackedLevel(long Uid, long? GovernorId, int? TcLevel);

/// <summary>
/// The town-centre levels of a kingdom's tracked players: each player's latest snapshot since <c>from</c> whose kingdom is that kingdom
/// (index <c>ix_player_snapshots_kid_day</c>). One day alone would hold only the players fetched that day, so the window is the insight
/// engine's sample days. Stored data only; the caller drops opted-out players through <see cref="Privacy.IPlayerPrivacy"/>.
/// </summary>
public sealed class KvkTownCenterReader(IMySqlDb db)
{
    public const string LatestSql =
        "SELECT s.uid AS Uid, s.governor_id AS GovernorId, s.tc_level AS TcLevel FROM player_snapshots s "
        + "JOIN (SELECT uid, MAX(day) AS day FROM player_snapshots WHERE kid = @Kid AND day >= @From GROUP BY uid) m ON m.uid = s.uid AND m.day = s.day "
        + "WHERE s.kid = @Kid";

    public async Task<IReadOnlyList<TrackedLevel>> LatestAsync(int kid, DateOnly from, CancellationToken ct) =>
        await db.QueryAsync<TrackedLevel>(LatestSql, new { Kid = kid, From = from.ToDateTime(TimeOnly.MinValue) }, readOnly: true, ct: ct);
}
