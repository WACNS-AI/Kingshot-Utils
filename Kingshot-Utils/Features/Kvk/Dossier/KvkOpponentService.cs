using System.Data.Common;
using System.Text.Json;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Microsoft.Extensions.Logging;

namespace Kingshot_Utils.Features.Kvk.Dossier;

/// <summary>A kingdom's current KvK opponent from stored data only (S3's quick chips use it). Never calls the API.</summary>
public interface IKvkOpponent
{
    /// <summary>Null when the kingdom has no pairing, is on a bye, or the pairings table is empty.</summary>
    Task<KvkOpponentInfo?> ForAsync(int kid, CancellationToken ct = default);
}

public sealed record KvkOpponentInfo(
    int Kid,
    string? Name,
    int OpponentKid,
    string? OpponentName,
    int? Season,
    string? Stage,
    KvkOpponentAlliance? TopAlliance,
    DateTimeOffset? DataTime
);

/// <summary>The opponent's strongest alliance, from the stored kingdom copy's alliance power board. Alliances only: no player is named here.</summary>
public sealed record KvkOpponentAlliance(long? Aid, string Tag, string? Name, long? Power);

/// <summary>
/// <see cref="IKvkOpponent"/> over the stored pairings (<see cref="KvkMatchupIndex.FindAsync"/>, either side of a pair) and the stored
/// <c>kingdom:{opp}</c> copy. A database failure is logged and reads as "no opponent known".
/// </summary>
public sealed class KvkOpponentService(KvkMatchupIndex index, StoredResourceStore store, ILogger<KvkOpponentService> log) : IKvkOpponent
{
    public async Task<KvkOpponentInfo?> ForAsync(int kid, CancellationToken ct = default)
    {
        try
        {
            if (await index.FindAsync(kid, ct) is not { } row)
                return null;
            var facts = await index.FactsAsync(ct);

            // The row may list this kingdom on either side.
            var (name, opp, oppName) =
                row.Kid == kid ? (row.Name, row.OpponentKid, row.OpponentName) : (row.OpponentName, (int?)row.Kid, row.Name);
            if (opp is not { } oppKid || oppKid == kid)
                return null;

            KvkOpponentAlliance? top = null;
            DateTimeOffset? dataTime = null;
            if (await store.GetAsync(new KingdomResource(oppKid).Key, ct) is { Status: MightPulseStatus.Ok } copy)
            {
                dataTime = copy.DataTime;
                var dto = Parse(copy.Json);
                var first = dto
                    ?.Boards?.FirstOrDefault(b => b.Key == "alliance_power")
                    ?.Rows?.Where(r => !string.IsNullOrWhiteSpace(r.Abbr))
                    .OrderBy(r => r.Rank)
                    .FirstOrDefault();
                if (first is not null)
                    top = new KvkOpponentAlliance(first.Aid, first.Abbr!, first.Name, first.Score);
                oppName ??= dto?.Kingdom?.Name;
            }

            return new KvkOpponentInfo(kid, name, oppKid, oppName, facts?.Season, facts?.Stage, top, dataTime);
        }
        catch (DbException ex)
        {
            log.LogWarning(ex, "The KvK opponent of kingdom {Kid} could not be read", kid);
            return null;
        }
    }

    private static KingdomDetailDto? Parse(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<KingdomDetailDto>(json, MightPulseJson.Options);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
