using System.Text.Json;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Features.Kvk.Dossier;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Kvk;

/// <summary><see cref="IKvkOpponent"/> (S3's quick chips): stored pairings and the stored kingdom copy only, from either side of a pair; null for a bye.</summary>
public sealed class KvkOpponentServiceTests
{
    private static async Task<SiteFactory> SeededAsync(bool storeKingdom)
    {
        var f = new SiteFactory();
        var dto = new KvkMatchupsDto
        {
            Season = 23,
            Stage = "resurrection",
            Matchups =
            [
                new KvkMatchupDto
                {
                    Kingdom = 1241,
                    Opponent = 1305,
                    OpponentName = "Far",
                },
                new KvkMatchupDto { Kingdom = 10 },
            ],
        };
        await f.Services.GetRequiredService<KvkMatchupIndex>().SyncAsync(dto, DateTimeOffset.UtcNow, CancellationToken.None);
        if (storeKingdom)
        {
            var json = JsonSerializer.Serialize(TestFixtures.Load<KingdomDetailDto>("kingdom_boards.json"), MightPulseJson.Options);
            await f
                .Services.GetRequiredService<StoredResourceStore>()
                .SaveAsync(new StoredCopy(new KingdomResource(1305).Key, json, MightPulseStatus.Ok, DateTimeOffset.UtcNow, 60, null, null));
        }

        return f;
    }

    private static IKvkOpponent Service(SiteFactory f) => f.Services.CreateScope().ServiceProvider.GetRequiredService<IKvkOpponent>();

    [Fact]
    public async Task The_opponent_and_its_top_alliance_come_from_stored_data()
    {
        using var f = await SeededAsync(storeKingdom: true);

        var info = await Service(f).ForAsync(1241);

        Assert.NotNull(info);
        Assert.Equal(1305, info.OpponentKid);
        Assert.Equal("Far", info.OpponentName);
        Assert.Equal(23, info.Season);
        Assert.Equal("NAM", info.TopAlliance?.Tag);
        Assert.NotNull(info.DataTime);
    }

    [Fact]
    public async Task Without_a_stored_kingdom_copy_there_is_no_top_alliance()
    {
        using var f = await SeededAsync(storeKingdom: false);

        var info = await Service(f).ForAsync(1241);

        Assert.Equal(1305, info?.OpponentKid);
        Assert.Null(info?.TopAlliance);
    }

    [Fact]
    public async Task A_bye_or_a_kingdom_not_in_the_draw_has_no_opponent()
    {
        using var f = await SeededAsync(storeKingdom: false);

        Assert.Null(await Service(f).ForAsync(10));
        Assert.Null(await Service(f).ForAsync(99));
    }
}
