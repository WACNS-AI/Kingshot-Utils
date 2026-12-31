using System.Text.Json;
using Kingshot_Utils.Features.Intel.Troops;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Intel;

/// <summary>
/// The troop mapper reads a block whose real shape is not recorded yet, so these use shapes assumed from the spec. When a real response is saved as a
/// fixture, add it here and confirm the mapping names before <c>api.include_troops</c> is switched on. No database needed.
/// </summary>
public class TroopsMapperTests
{
    private static PlayerTroops? Map(string json) => TroopsMapper.Map(new TroopsDto(JsonDocument.Parse(json).RootElement.Clone()));

    [Fact]
    public void An_object_keyed_by_type_gives_tier_and_truegold()
    {
        var t = Map("""{"infantry":{"tier":11,"truegold":3},"cavalry":{"tier":10,"tg":0},"archer":{"troop_tier":9}}""")!;
        Assert.Equal(new TroopType(11, 3), t.Infantry);
        Assert.Equal(new TroopType(10, 0), t.Cavalry);
        Assert.Equal(new TroopType(9, null), t.Archer);
        Assert.Equal(11, t.BestTier);
    }

    [Fact]
    public void The_shape_in_the_api_docs_is_read_with_its_truegold_levels()
    {
        // The example of api.mightpulse.com (Player, troops), 2026-12-30: "truegold" is a yes/no, the level is "truegold_level".
        var t = Map(
            """
            {
              "updated_at": 1796385600.0,
              "infantry": { "tier": 11, "truegold": true, "truegold_level": 4 },
              "cavalry":  { "tier": 11, "truegold": true, "truegold_level": 3 },
              "archer":   { "tier": 10, "truegold": false, "truegold_level": 5 }
            }
            """
        )!;
        Assert.Equal(new TroopType(11, 4), t.Infantry);
        Assert.Equal(new TroopType(11, 3), t.Cavalry);
        Assert.Equal(new TroopType(10, 5), t.Archer);
    }

    [Fact]
    public void A_wrapper_and_plural_names_are_read()
    {
        var t = Map("""{"troops":{"Infantry":{"level":"T8"},"archers":7}}""")!;
        Assert.Equal(8, t.Infantry.Tier);
        Assert.Equal(7, t.Archer.Tier);
        Assert.Null(t.Cavalry.Tier);
    }

    [Fact]
    public void An_array_of_typed_objects_is_read()
    {
        var t = Map("""[{"type":"cavalry","tier":6,"truegold":1},{"type":"infantry","tier":5}]""")!;
        Assert.Equal(new TroopType(6, 1), t.Cavalry);
        Assert.Equal(5, t.Infantry.Tier);
    }

    [Fact]
    public void Counts_are_never_read_and_an_unreadable_type_is_skipped_not_zeroed()
    {
        var t = Map("""{"infantry":{"count":123456,"tier":4},"cavalry":{"count":99},"archer":"many"}""")!;
        Assert.Equal(4, t.Infantry.Tier);
        Assert.Null(t.Cavalry.Tier);
        Assert.Null(t.Archer.Tier);
        Assert.Equal(4, t.BestTier);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"hidden\"")]
    [InlineData("{}")]
    [InlineData("""{"hidden":true,"infantry":{"tier":5}}""")]
    [InlineData("""{"infantry":{"tier":0},"cavalry":{"tier":999}}""")]
    [InlineData("""{"infantry":{"count":5}}""")]
    public void A_block_with_nothing_readable_gives_null_never_zeros(string json) => Assert.Null(Map(json));

    [Fact]
    public void A_missing_block_gives_null() => Assert.Null(TroopsMapper.Map(null));

    [Fact]
    public void The_troops_block_is_kept_raw_on_the_player_whatever_its_shape()
    {
        var p = JsonSerializer.Deserialize<PlayerDto>("""{"uid":5,"troops":{"anything":[1,2]}}""", MightPulseJson.Options)!;
        Assert.Equal(JsonValueKind.Object, p.Troops!.Raw.ValueKind);
        Assert.Null(JsonSerializer.Deserialize<PlayerDto>("""{"uid":5,"troops":null}""", MightPulseJson.Options)!.Troops);
        Assert.Null(JsonSerializer.Deserialize<PlayerDto>("""{"uid":5}""", MightPulseJson.Options)!.Troops);
        Assert.Contains("\"anything\"", JsonSerializer.Serialize(p, MightPulseJson.Options));
    }

    [Fact]
    public void The_troops_include_is_a_flag_of_its_own_and_all_stays_the_recorded_wire_form()
    {
        Assert.Equal("base,heroes,ranks,gov_gear", PlayerIncludes.All.ToQueryValue());
        Assert.Equal("base,heroes,ranks,gov_gear,troops", PlayerIncludes.AllWithTroops.ToQueryValue());
        Assert.Equal("troops", PlayerIncludes.Troops.ToQueryValue());
    }

    [Fact]
    public void The_include_setting_defaults_off()
    {
        var def = Assert.Single(TroopSettings.Definitions);
        Assert.Equal("api.include_troops", def.Key);
        Assert.Equal(false, def.Default);
    }

    [Fact]
    public void Badges_follow_the_type_order_and_leave_out_a_type_with_nothing_known()
    {
        var stored = new StoredTroops(new PlayerTroops(new TroopType(11, 3), default, new TroopType(null, 2)), new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc));
        var vm = TroopBadgesVm.From(stored);
        Assert.Equal(["infantry", "archer"], vm.Badges.Select(b => b.Type));
        Assert.Equal(new TroopBadgeVm("archer", null, 2), vm.Badges[1]);
        Assert.Empty(TroopBadgesVm.From(null).Badges);
    }

    [Fact]
    public void The_quota_consumer_adds_no_request_of_its_own()
    {
        var c = new TroopsQuotaConsumer();
        Assert.True(c.Informational);
        Assert.Equal("api.include_troops", c.EnabledSettingKey);
        Assert.All(
            new[] { Kingshot_Utils.Features.Quota.QuotaScenario.NormalDay, Kingshot_Utils.Features.Quota.QuotaScenario.KvkPrepDay },
            s => Assert.All(
                c.Estimate(new Kingshot_Utils.Features.Quota.QuotaContext(new SiteSettings(), new Kingshot_Utils.Features.Quota.SettingsView(new Dictionary<string, object>()), Kingshot_Utils.Features.Quota.QuotaFacts.Empty, s)),
                l => Assert.Equal(0, l.CallsPerDay)
            )
        );
    }
}
