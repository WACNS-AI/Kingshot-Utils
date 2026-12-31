using Kingshot_Utils.Features.Transfers;
using Kingshot_Utils.MightPulse.Dtos;

namespace Kingshot_Utils.Tests.Transfers;

public class TransferRowsTests
{
    private static TransferMoveDto Dto(long? uid = 1, long? governor = 2, int? from = 1605, int? to = 1601, string? name = "A") =>
        new() { Uid = uid, GovernorId = governor, FromKingdom = from, ToKingdom = to, NickName = name };

    [Fact]
    public void Every_field_of_a_row_is_carried_over()
    {
        var dto = Dto() with { AllianceAbbr = "TAG", Power = 512_000_000, TownCenterLevel = 30, SeenAt = 1794355200.0 };
        var move = Assert.Single(TransferRows.From([dto]));
        Assert.Equal(new TransferMove(1, 2, "A", "TAG", 512_000_000, 30, 1605, 1601, new DateTime(2026, 11, 11, 0, 0, 0, DateTimeKind.Utc)), move);
    }

    [Fact]
    public void Rows_that_name_no_player_or_no_move_are_skipped()
    {
        Assert.Empty(TransferRows.From(null));
        Assert.Empty(
            TransferRows.From([
                null!,
                Dto(uid: null),
                Dto(uid: 0),
                Dto(governor: null),
                Dto(governor: 0),
                Dto(from: null),
                Dto(to: null),
                Dto(from: 1601, to: 1601),
            ])
        );
    }

    [Fact]
    public void The_last_row_of_a_player_wins()
    {
        var moves = TransferRows.From([Dto(name: "old"), Dto(uid: 9), Dto(name: "new", to: 1500)]);
        Assert.Equal(2, moves.Count);
        var mine = Assert.Single(moves, m => m.Uid == 1);
        Assert.Equal(("new", 1500), (mine.Name, mine.ToKid));
    }

    [Fact]
    public void A_town_center_that_cannot_be_stored_is_not_available()
    {
        Assert.Null(Assert.Single(TransferRows.From([Dto() with { TownCenterLevel = 100_000 }])).TownCenter);
    }

    [Fact]
    public void Unix_seconds_become_utc_times()
    {
        var at = TransferRows.Utc(1794355200.0);
        Assert.Equal(new DateTime(2026, 11, 11, 0, 0, 0, DateTimeKind.Utc), at);
        Assert.Equal(DateTimeKind.Utc, at!.Value.Kind);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(-1d)]
    [InlineData(0d)]
    [InlineData(1e18)]
    public void A_time_that_is_no_time_is_null(double? seconds) => Assert.Null(TransferRows.Utc(seconds));
}
