using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Paging;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

public class KvkMatchupIndexTests : IClassFixture<SiteFactory>
{
    private readonly SiteFactory _f;

    public KvkMatchupIndexTests(SiteFactory f) => _f = f;

    private KvkMatchupIndex Index => _f.Services.GetRequiredService<KvkMatchupIndex>();

    /// <summary>Each test gets its own data time, so the index's in-memory "already synced" marker never leaks between tests.</summary>
    private static DateTimeOffset At(int minute) => new DateTimeOffset(2026, 11, 23, 12, 0, 0, TimeSpan.Zero).AddMinutes(minute);

    private async Task Reset() => await _f.Services.GetRequiredService<IMySqlDb>().ExecuteAsync("DELETE FROM kvk_matchups");

    /// <summary>Kingdoms 1..120, paired 1-2, 3-4, ... with names set.</summary>
    private static KvkMatchupsDto Pairings120() =>
        new()
        {
            Season = 23,
            Stage = "resurrection",
            Matchups = Enumerable
                .Range(1, 120)
                .Select(k => new KvkMatchupDto
                {
                    Kingdom = k,
                    KingdomName = $"K{k}",
                    Opponent = k % 2 == 1 ? k + 1 : k - 1,
                    OpponentName = $"O{k}",
                })
                .ToList(),
        };

    private static KvkMatchupsDto Pairings(int count) =>
        new()
        {
            Season = 23,
            Stage = "resurrection",
            Matchups = Enumerable
                .Range(1, count)
                .Select(k => new KvkMatchupDto { Kingdom = k, KingdomName = $"K{k}", Opponent = k % 2 == 1 ? k + 1 : k - 1 })
                .ToList(),
        };

    [Fact]
    public async Task Sync_fills_the_table_and_page_returns_only_one_page()
    {
        await Reset();
        Assert.True(await Index.SyncAsync(Pairings120(), At(1), CancellationToken.None));

        var page = await Index.PageAsync(PageRequest.From(2, 25), null, CancellationToken.None);

        Assert.Equal(25, page.Items.Count);
        Assert.Equal(120, page.Total);
        Assert.Equal(26, page.Items[0].Kid);
        Assert.Equal(5, page.Pages);
    }

    [Fact]
    public void Query_text_is_bounded()
    {
        Assert.Contains("LIMIT @Size OFFSET @Offset", KvkMatchupIndex.PageSql);
        Assert.Contains("LIMIT @Size OFFSET @Offset", KvkMatchupIndex.PageForKingdomSql);
        Assert.DoesNotContain("SELECT *", KvkMatchupIndex.PageSql);
        Assert.DoesNotContain("SELECT *", KvkMatchupIndex.PageForKingdomSql);
    }

    [Fact]
    public async Task A_page_past_the_end_returns_the_last_page()
    {
        await Reset();
        await Index.SyncAsync(Pairings120(), At(2), CancellationToken.None);

        var page = await Index.PageAsync(PageRequest.From(999, 25), null, CancellationToken.None);

        Assert.Equal(5, page.Page);
        Assert.Equal(20, page.Items.Count);
    }

    [Fact]
    public async Task Size_is_respected_for_a_tiny_page()
    {
        await Reset();
        await Index.SyncAsync(Pairings120(), At(3), CancellationToken.None);

        var page = await Index.PageAsync(PageRequest.From(1, 5), null, CancellationToken.None);

        Assert.Equal(5, page.Items.Count);
    }

    [Fact]
    public async Task Filter_matches_either_side()
    {
        await Reset();
        // Kingdom 1 is paired with 118. Every other kingdom is a bye, so only the 1-118 pairing matches.
        var dto = new KvkMatchupsDto
        {
            Season = 23,
            Stage = "resurrection",
            Matchups = Enumerable
                .Range(1, 120)
                .Select(k => new KvkMatchupDto
                {
                    Kingdom = k,
                    Opponent = k == 1 ? 118 : k == 118 ? 1 : null,
                })
                .ToList(),
        };
        await Index.SyncAsync(dto, At(4), CancellationToken.None);

        var page = await Index.PageAsync(PageRequest.From(1, 25), 118, CancellationToken.None);

        Assert.Contains(page.Items, r => r.Kid == 1);
        Assert.Contains(page.Items, r => r.Kid == 118);
        Assert.Equal(2, page.Total);
    }

    [Fact]
    public async Task Same_data_time_does_not_resync_and_a_new_one_replaces()
    {
        await Reset();
        Assert.True(await Index.SyncAsync(Pairings120(), At(5), CancellationToken.None));
        Assert.False(await Index.SyncAsync(Pairings120(), At(5), CancellationToken.None));

        Assert.True(await Index.SyncAsync(Pairings(10), At(6), CancellationToken.None));

        var facts = await Index.FactsAsync(CancellationToken.None);
        Assert.NotNull(facts);
        Assert.Equal(10, facts.Pairings);
    }

    [Fact]
    public async Task Facts_are_null_when_empty_and_carry_season_and_stage()
    {
        await Reset();
        Assert.Null(await Index.FactsAsync(CancellationToken.None));

        var fixture = TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json");
        await Index.SyncAsync(fixture, At(7), CancellationToken.None);

        var facts = await Index.FactsAsync(CancellationToken.None);
        Assert.NotNull(facts);
        Assert.Equal(23, facts.Season);
        Assert.Equal("resurrection", facts.Stage);
    }

    [Fact]
    public async Task Find_returns_the_pairing_of_either_side_or_null()
    {
        await Reset();
        // Only kingdom 1 has a row; 118 appears as its opponent.
        var dto = new KvkMatchupsDto
        {
            Season = 23,
            Stage = "resurrection",
            Matchups = [new KvkMatchupDto { Kingdom = 1, KingdomName = "One", Opponent = 118, OpponentName = "Other" }],
        };
        await Index.SyncAsync(dto, At(8), CancellationToken.None);

        var asOpponent = await Index.FindAsync(118, CancellationToken.None);
        Assert.NotNull(asOpponent);
        Assert.Equal(1, asOpponent.Kid);
        Assert.Equal(118, asOpponent.OpponentKid);

        Assert.Null(await Index.FindAsync(999, CancellationToken.None));
    }

    [Fact]
    public async Task A_bye_row_has_a_null_opponent()
    {
        await Reset();
        var fixture = TestFixtures.Load<KvkMatchupsDto>("kvk_matchups.json");
        await Index.SyncAsync(fixture, At(9), CancellationToken.None);

        var bye = await Index.FindAsync(10, CancellationToken.None);

        Assert.NotNull(bye);
        Assert.Null(bye.OpponentKid);
        Assert.Null(bye.OpponentName);
    }
}
