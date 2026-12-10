using System.Globalization;
using Kingshot_Utils.Features.History;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Intel.Targets;

/// <summary>
/// Turns stored targets into what the page and the other features read: name, power, 7-day change, trend, last change and data age. Reads stored
/// history only (no MightPulse call), in a fixed number of queries however many targets there are. Players who opted out are dropped.
/// </summary>
[ListsPlayers(PrivacySurface.Target)]
public sealed class TargetSummaries(
    TargetStore store,
    HistoryService history,
    HistoryStore historyStore,
    IPlayerPrivacy privacy,
    IStringLocalizer<SharedResource> l,
    TimeProvider time
)
{
    public const string TrendUp = "up", TrendDown = "down", TrendFlat = "flat";

    /// <summary>The trend of a 7-day change: up, down or flat; null when there is no baseline (never a made-up flat).</summary>
    public static string? TrendOf(long? delta7) => delta7 is null ? null : delta7 > 0 ? TrendUp : delta7 < 0 ? TrendDown : TrendFlat;

    /// <summary>The page address of a target.</summary>
    public static string HrefOf(TargetRow t) =>
        t.Kind switch
        {
            TargetKind.Player => "/players/" + t.Key,
            TargetKind.Alliance => "/alliances/" + (t.Kid ?? 0).ToString(CultureInfo.InvariantCulture) + "/" + Uri.EscapeDataString(t.Tag ?? ""),
            _ => "/kingdoms/" + t.Key,
        };

    /// <summary>The user's targets without the players who opted out, in the order given.</summary>
    public async Task<IReadOnlyList<TargetRow>> VisibleAsync(IReadOnlyList<TargetRow> rows, CancellationToken ct)
    {
        var players = rows.Where(r => r.Kind == TargetKind.Player).ToList();
        if (players.Count == 0)
            return rows;
        var hidden = new HashSet<long>();
        var kept = await privacy.FilterAsync(
            players,
            r => new PlayerRef(r.GovernorId, r.Uid?.ToString(CultureInfo.InvariantCulture)),
            PrivacySurface.Target,
            ct
        );
        var keptIds = kept.Select(r => r.Id).ToHashSet();
        foreach (var p in players.Where(p => !keptIds.Contains(p.Id)))
            hidden.Add(p.Id);
        return hidden.Count == 0 ? rows : rows.Where(r => !hidden.Contains(r.Id)).ToList();
    }

    /// <summary>
    /// One <see cref="TargetItem"/> per row, in the order given. <paramref name="refreshed"/> is the set of <c>kind:key</c> the daily job refreshes (null: do not mark any).
    /// Fills the uid or aid of a target the first time a snapshot exists.
    /// </summary>
    public async Task<IReadOnlyList<TargetItem>> BuildAsync(IReadOnlyList<TargetRow> rows, IReadOnlySet<string>? refreshed, int deadAfterDays, CancellationToken ct)
    {
        if (rows.Count == 0)
            return [];
        var today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);

        var players = rows.Where(r => r.Kind == TargetKind.Player && r.GovernorId is not null).ToList();
        var playerIds = players
            .Select(r => (long.Parse(r.GovernorId!, NumberStyles.None, CultureInfo.InvariantCulture), r.Uid))
            .DistinctBy(p => p.Item1)
            .ToList();
        var playerData = await history.WatchedPlayerChangesAsync(playerIds, ct);
        var playerUid = playerIds.Where(p => p.Uid is not null).ToDictionary(p => p.Item1, p => p.Uid!.Value);
        var unknownUid = playerIds.Where(p => p.Uid is null).Select(p => p.Item1).ToList();
        foreach (var (gid, uid) in await historyStore.UidsOfGovernorsAsync(unknownUid, ct))
            playerUid[gid] = uid;

        var alliances = rows.Where(r => r.Kind == TargetKind.Alliance && r.Kid is not null && r.Tag is not null).ToList();
        var allianceKeys = alliances.Select(r => (r.Kid!.Value, r.Tag!, r.Aid)).DistinctBy(a => (a.Item1, a.Item2)).ToList();
        var allianceData = await history.WatchedAllianceChangesAsync(allianceKeys, ct);
        var allianceAid = allianceKeys.Where(a => a.Item3 is not null).ToDictionary(a => (a.Item1, a.Item2), a => a.Item3!.Value);
        foreach (var (key, aid) in await historyStore.AidsOfAsync(allianceKeys.Where(a => a.Item3 is null).Select(a => (a.Item1, a.Item2)).ToList(), ct))
            allianceAid[key] = aid;

        var kingdoms = await history.WatchedKingdomChangesAsync(rows.Where(r => r.Kind == TargetKind.Kingdom && r.Kid is not null).Select(r => r.Kid!.Value).ToList(), ct);
        var lastChanges = await store.LastChangesAsync(playerUid.Values.Distinct().ToList(), allianceAid.Values.Distinct().ToList(), ct);

        // Targets with nothing stored in the 7-day window: their newest snapshot however old, so the name and the "No data for N days" chip still show.
        var staleUids = playerIds
            .Where(p => playerData.GetValueOrDefault(p.Item1)?.LatestDay is null && playerUid.ContainsKey(p.Item1))
            .Select(p => playerUid[p.Item1])
            .ToList();
        var staleAids = allianceKeys
            .Where(a => allianceData.GetValueOrDefault((a.Item1, a.Item2))?.LatestDay is null && allianceAid.ContainsKey((a.Item1, a.Item2)))
            .Select(a => allianceAid[(a.Item1, a.Item2)])
            .ToList();
        var staleKids = kingdoms.Where(k => k.Value.LatestDay is null).Select(k => k.Key).ToList();
        var older = await store.LatestAsync(staleUids, staleAids, staleKids, ct);

        var items = new List<TargetItem>(rows.Count);
        foreach (var t in rows)
        {
            WatchedChange? data = null;
            long? uid = t.Uid, aid = t.Aid;
            (string Kind, DateOnly Day)? last = null;
            switch (t.Kind)
            {
                case TargetKind.Player when t.GovernorId is not null:
                    var gid = long.Parse(t.GovernorId, NumberStyles.None, CultureInfo.InvariantCulture);
                    data = playerData.GetValueOrDefault(gid);
                    uid ??= playerUid.TryGetValue(gid, out var u) ? u : null;
                    if (uid is { } pu && lastChanges.TryGetValue(("player", pu), out var pl))
                        last = pl;
                    break;
                case TargetKind.Alliance when t.Kid is not null && t.Tag is not null:
                    data = allianceData.GetValueOrDefault((t.Kid.Value, t.Tag));
                    aid ??= allianceAid.TryGetValue((t.Kid.Value, t.Tag), out var a) ? a : null;
                    if (aid is { } al && lastChanges.TryGetValue(("alliance", al), out var ll))
                        last = ll;
                    break;
                case TargetKind.Kingdom when t.Kid is not null:
                    data = kingdoms.GetValueOrDefault(t.Kid.Value);
                    break;
            }

            if (data?.LatestDay is null)
            {
                var fallback = t.Kind switch
                {
                    TargetKind.Player => uid is { } ou ? older.Players.GetValueOrDefault(ou) : null,
                    TargetKind.Alliance => aid is { } oa ? older.Alliances.GetValueOrDefault(oa) : null,
                    _ => t.Kid is { } ok ? older.Kingdoms.GetValueOrDefault(ok) : null,
                };
                data = fallback ?? data;
            }

            if ((uid is not null && t.Uid is null) || (aid is not null && t.Aid is null))
                await store.FillIdsAsync(t.Id, t.Uid is null ? uid : null, t.Aid is null ? aid : null, ct);

            var day = data?.LatestDay;
            int? deadDays = day is { } d && deadAfterDays > 0 && today.DayNumber - d.DayNumber >= deadAfterDays ? today.DayNumber - d.DayNumber : null;
            var title = TitleOf(t, data?.Name);
            var summary = new TargetSummary(
                t.Id,
                t.Kind,
                t.Key,
                title,
                t.Tag,
                t.Kid,
                data?.Power,
                data?.Change7d,
                TrendOf(data?.Change7d),
                last?.Kind,
                last?.Day,
                t.GroupName,
                t.Note,
                t.AlertEnabled,
                day is { } dd ? new DateTimeOffset(dd.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null
            );
            items.Add(
                new TargetItem(
                    summary,
                    t.GroupId,
                    HrefOf(t),
                    TargetCoverage.Id(t.Kind, t.Key),
                    deadDays,
                    data?.Power is null && day is null,
                    refreshed is not null && !refreshed.Contains(TargetCoverage.Id(t.Kind, t.Key))
                )
            );
        }

        return items;
    }

    /// <summary>The name a target is shown by: the stored name, or "Player 123", the tag of an alliance, "Kingdom 240".</summary>
    private string TitleOf(TargetRow t, string? name) =>
        t.Kind switch
        {
            TargetKind.Player => !string.IsNullOrWhiteSpace(name) ? name : string.Format(CultureInfo.CurrentCulture, l["Targets.Title.Player"].Value, t.Key),
            TargetKind.Alliance => !string.IsNullOrWhiteSpace(name) ? name : t.Tag ?? t.Key,
            _ => string.Format(CultureInfo.CurrentCulture, l["Targets.Title.Kingdom"].Value, t.Key),
        };
}
