using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;

namespace Kingshot_Utils.Tests.Storage;

public class MightPulseResourceTests
{
    public static TheoryData<MightPulseResource, string> Samples =>
        new()
        {
            { new PlayerResource("177028650", PlayerIdType.GovernorId), "player:governor:177028650" },
            { new PlayerResource("12345678", PlayerIdType.Uid), "player:uid:12345678" },
            { new PlayersBatchResource(["300000", "100000", "200000"]), "players:100000,200000,300000" },
            { new AllianceResource(245, "AbC"), "alliance:245:AbC" },
            { new AllianceMembersResource(245, "AbC"), "alliancefull:245:AbC" },
            { new KingdomResource(245), "kingdom:245" },
            { new RanksResource(245, "personal_power"), "ranks:245:personal_power" },
            { new EventsResource(245), "events:245" },
            { new KvkResource(245), "kvk:245" },
            { new KvkScoresResource(245), "kvkscores:245" },
            { new KvkMatchupsResource(), "kvkmatchups" },
            { new KingdomsPageResource(2, 24), "kingdoms:2:24" },
            { new TransfersResource(), "transfers" },
            { new TransferGroupResource("2026-11", 6), "transfergroup:2026-11:6" },
            { new KingdomTransfersResource(1501, "2026-11"), "kingdomtransfers:1501:2026-11" },
        };

    [Theory]
    [MemberData(nameof(Samples))]
    public void Every_subtype_round_trips_through_TryParse(MightPulseResource resource, string expectedKey)
    {
        Assert.Equal(expectedKey, resource.Key);
        Assert.True(MightPulseResource.TryParse(resource.Key, out var parsed));
        Assert.NotNull(parsed);
        Assert.Equal(resource.GetType(), parsed!.GetType());
        Assert.Equal(resource.Key, parsed.Key);
    }

    [Fact]
    public void Parsed_resources_carry_their_fields()
    {
        Assert.True(MightPulseResource.TryParse("alliance:245:AbC", out var a));
        var alliance = Assert.IsType<AllianceResource>(a);
        Assert.Equal(245, alliance.Kid);
        Assert.Equal("AbC", alliance.Tag);

        Assert.True(MightPulseResource.TryParse("players:100000,200000", out var p));
        Assert.Equal(["100000", "200000"], Assert.IsType<PlayersBatchResource>(p).Ids);
    }

    [Theory]
    [InlineData("")]
    [InlineData("player:governor:abc")]
    [InlineData("kingdom:0")]
    [InlineData("kingdom:9999999")]
    [InlineData("ranks:1:not-a-board")]
    [InlineData("x:1")]
    [InlineData("kingdom:245:extra")]
    [InlineData("KINGDOM:245")]
    [InlineData("players:200000,100000")]
    [InlineData("alliance:245:ABCDEFGHIJK")]
    [InlineData("kingdoms:0:24")]
    public void TryParse_rejects(string key)
    {
        Assert.False(MightPulseResource.TryParse(key, out var r));
        Assert.Null(r);
    }

    [Fact]
    public void TryParse_rejects_null_and_a_300_char_string()
    {
        Assert.False(MightPulseResource.TryParse(null, out _));
        Assert.False(MightPulseResource.TryParse(new string('a', 300), out _));
        Assert.False(MightPulseResource.TryParse("alliance:1:" + new string('a', 300), out _));
    }
}
