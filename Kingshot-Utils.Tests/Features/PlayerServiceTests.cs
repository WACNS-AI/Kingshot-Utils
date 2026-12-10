using System.Text.Json;
using Kingshot_Utils.Features.Players;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Features;

public class PlayerServiceTests
{
    private static PlayerService Service(FakeMightPulseClient fake) =>
        new(fake, Options.Create(new MightPulseOptions { BaseUrl = "https://api.mightpulse.com/v1" }));

    [Fact]
    public async Task Profile_has_no_location_or_shield_unless_granted()
    {
        var fake = new FakeMightPulseClient();
        var dto = TestFixtures.Load<PlayerDto>("player_full.json");
        fake.Player.Returns(dto with { Player = dto.Player! with { ShieldEndtime = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds() } });

        var none = (await Service(fake).GetProfileAsync("183828662", CancellationToken.None)).Model!;
        Assert.Equal((null, null, null), (none.X, none.Y, none.Shield));

        var all = (await Service(fake).GetProfileAsync("183828662", CancellationToken.None, Kingshot_Utils.Features.Sensitive.SensitiveGrants.All)).Model!;
        Assert.Equal((470, 502), (all.X, all.Y));
        Assert.Equal(Kingshot_Utils.Features.Sensitive.ShieldKind.Shield, all.Shield!.Kind);

        var shieldOnly = (await Service(fake).GetProfileAsync("183828662", CancellationToken.None, new(false, true))).Model!;
        Assert.Null(shieldOnly.X);
        Assert.NotNull(shieldOnly.Shield);
    }

    private static JsonElement Json(string raw) => JsonDocument.Parse(raw).RootElement.Clone();

    [Fact]
    public async Task Profile_requests_every_include_and_maps_the_recorded_player()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));

        var page = await Service(fake).GetProfileAsync("183828662", CancellationToken.None, Kingshot_Utils.Features.Sensitive.SensitiveGrants.All);

        Assert.Equal(("183828662", PlayerIncludes.All), fake.LastPlayerRequest);
        Assert.Equal(MightPulseStatus.Ok, page.Status);
        var p = Assert.IsType<PlayerProfileVm>(page.Model);
        Assert.Equal("183828662", p.GovernorId);
        Assert.Equal("ManOfSteel", p.NickName);
        Assert.Equal(1241, p.Kid);
        Assert.Equal("ULU", p.Alliance?.Tag);
        Assert.Equal("TURAN", p.Alliance?.Name);
        Assert.Equal("R4", p.Alliance?.RankLabel);
        Assert.Equal(1032701402, p.Power);
        Assert.Equal(48739416, p.Kills);
        Assert.Equal(70, p.TownCenterLevel);
        Assert.Null(p.Vip); // recorded as null: must stay "not available", never 0
        Assert.Equal((470, 502), (p.X, p.Y));
        Assert.StartsWith("https://got-global-avatar.akamaized.net/", p.AvatarUrl);
    }

    [Fact]
    public async Task Profile_maps_heroes_with_icons_resolved_against_the_api_origin()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));

        var p = (await Service(fake).GetProfileAsync("183828662", CancellationToken.None)).Model!;

        Assert.Equal(5, p.Heroes.Count);
        var longFei = p.Heroes[0];
        Assert.Equal("Long Fei", longFei.Name);
        Assert.Equal("https://api.mightpulse.com/assets/icons/hero_headpic_50024.png", longFei.IconUrl);
        Assert.Equal(80, longFei.Level);
        Assert.Equal(5, longFei.Stars);
        Assert.Equal([5, 5, 5], longFei.SkillLevels);
        Assert.Equal("Immortal's Flask", longFei.ExclusiveGear?.Name);
        Assert.Equal(10, longFei.ExclusiveGear?.Level);
        Assert.Equal(4, longFei.Gear.Count);
        Assert.Equal(new HeroGearVm("Helmet", "Champion's Helm", 119, 12, "Red Gear", true) { Quality = 5 }, longFei.Gear[0]);
        Assert.Null(p.Heroes.Single(h => h.Name == "Amane").ExclusiveGear);
    }

    [Fact]
    public async Task Profile_maps_rank_boards_and_hidden_governor_gear()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json"));

        var p = (await Service(fake).GetProfileAsync("183828662", CancellationToken.None)).Model!;

        var power = p.Ranks[0];
        Assert.Equal("personal_power", power.BoardSlug);
        Assert.Equal(1032701402, power.Value);
        Assert.Equal(1, power.KingdomRank);
        var coliseum = p.Ranks.Single(r => r.BoardSlug == "coliseum");
        Assert.Equal("72-9", coliseum.ValueLabel);
        Assert.Contains(p.Ranks, r => r.BoardSlug == "master_power" || r.BoardSlug == "radiant_spire");
        Assert.True(p.GovGear?.Hidden);
        Assert.Empty(p.GovGear!.Items);
    }

    [Fact]
    public async Task Profile_reads_visible_governor_gear_items_defensively()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(
            TestFixtures.Load<PlayerDto>("player_full.json") with
            {
                GovGear = new GovGearDto
                {
                    Hidden = false,
                    Items = [Json("""{"name":"Crown","slot":"Head","level":"12","quality_label":"Mythic"}"""), Json("7")],
                },
            }
        );

        var p = (await Service(fake).GetProfileAsync("183828662", CancellationToken.None)).Model!;

        Assert.False(p.GovGear!.Hidden);
        var item = Assert.Single(p.GovGear.Items);
        Assert.Equal(new GovGearItemVm("Crown", "Head", 12, "Mythic"), item);
    }

    [Fact]
    public async Task Pending_profile_carries_retry_after_and_defaults_to_five_seconds()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Enqueue(new(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(7))).Enqueue(new(MightPulseStatus.Pending));
        var service = Service(fake);

        var first = await service.GetProfileAsync("183828662", CancellationToken.None);
        var second = await service.GetProfileAsync("183828662", CancellationToken.None);

        Assert.Equal(MightPulseStatus.Pending, first.Status);
        Assert.Null(first.Model);
        Assert.Equal(7, first.RetryAfterSeconds);
        Assert.Equal(5, second.RetryAfterSeconds);
    }

    [Fact]
    public async Task Stale_profile_keeps_the_model_and_the_age()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Result = new(MightPulseStatus.Ok, TestFixtures.Load<PlayerDto>("player_full.json"), IsStale: true, AgeSeconds: 900);

        var page = await Service(fake).GetProfileAsync("183828662", CancellationToken.None);

        Assert.NotNull(page.Model);
        Assert.True(page.IsStale);
        Assert.Equal(900, page.AgeSeconds);
    }

    [Fact]
    public async Task Ok_without_a_player_body_is_treated_as_not_found()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(new PlayerDto { Ok = true });

        var page = await Service(fake).GetProfileAsync("183828662", CancellationToken.None);

        Assert.Equal(MightPulseStatus.NotFound, page.Status);
        Assert.Null(page.Model);
    }

    [Fact]
    public async Task Compare_uses_one_batch_call_with_base_and_ranks_in_requested_order()
    {
        var fake = new FakeMightPulseClient();
        fake.PlayersBatch.Returns(
            TestFixtures.Load<PlayersBatchDto>("players_batch.json") with
            {
                NotFound = [Json("99999999")],
                Pending = [Json("\"88888888\"")],
            }
        );
        string[] ids = ["177028650", "134423818", "99999999", "182042648", "88888888"];

        var page = await Service(fake).CompareAsync(ids, CancellationToken.None);

        Assert.Equal(1, fake.PlayersBatch.Calls);
        Assert.Equal(0, fake.Player.Calls);
        Assert.Equal(PlayerIncludes.Base | PlayerIncludes.Ranks, fake.LastBatchRequest?.Include);
        Assert.Equal(ids, fake.LastBatchRequest?.Ids);
        var vm = page.Model!;
        Assert.Equal(["177028650", "134423818", "182042648"], vm.Rows.Select(r => r.GovernorId));
        Assert.Equal("Vague88", vm.Rows[0].NickName);
        Assert.Equal("NAM", vm.Rows[0].AllianceTag);
        Assert.Null(vm.Rows[0].PowerRank); // fixture recorded with base only
        Assert.Equal(948555769L + 553061024L + 484904804L, vm.TotalPower);
        Assert.Equal(["99999999"], vm.NotFound);
        Assert.Equal(["88888888"], vm.Pending);
        Assert.True(page.IsStale); // players came back with fresh=false
        Assert.Equal(10290, page.AgeSeconds);
    }

    [Fact]
    public async Task Compare_with_no_ids_makes_no_call()
    {
        var fake = new FakeMightPulseClient();

        var page = await Service(fake).CompareAsync([], CancellationToken.None);

        Assert.Equal(MightPulseStatus.InvalidRequest, page.Status);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Compare_passes_through_an_unavailable_batch()
    {
        var fake = new FakeMightPulseClient();
        fake.PlayersBatch.Returns(MightPulseStatus.Unavailable);

        var page = await Service(fake).CompareAsync(["12345678"], CancellationToken.None);

        Assert.Equal(MightPulseStatus.Unavailable, page.Status);
        Assert.Null(page.Model);
    }
}
