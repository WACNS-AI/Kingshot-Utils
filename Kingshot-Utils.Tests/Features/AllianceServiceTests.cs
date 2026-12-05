using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Features;

public class AllianceServiceTests
{
    private static AllianceService Service(FakeMightPulseClient fake) => new(fake, Options.Create(new MightPulseOptions()));

    private static AllianceDetailsVm Side(string tag, long? aid, params (long? Power, int? Tc)[] members) =>
        new()
        {
            Kid = 1241,
            Tag = tag,
            Aid = aid,
            Roster = members
                .Select((m, i) => new AllianceMemberVm((1000 + i).ToString(), $"m{i}", m.Power, m.Tc, null, 1, "R1", null))
                .ToList(),
        };

    [Fact]
    public void Compare_computes_totals_averages_and_tc_buckets()
    {
        var a = Side("AAA", 1, (1000, 20), (500, 21), (300, 24), (200, 25), (100, 29), (400, 30), (null, null));
        var b = Side("BBB", 2, (90, 35), (10, 5));

        var vm = AllianceCompare.Build(a, b);

        Assert.Equal(7, vm.A.MemberCount);
        Assert.Equal(2500, vm.A.TotalPower);
        Assert.Equal(417, vm.A.AveragePower); // 2500 / 6 members with power, rounded
        Assert.Equal(1000, vm.A.MaxPower);
        Assert.Equal(1, vm.A.TcBuckets["≤20"]);
        Assert.Equal(2, vm.A.TcBuckets["21–24"]);
        Assert.Equal(2, vm.A.TcBuckets["25–29"]);
        Assert.Equal(1, vm.A.TcBuckets["30+"]);

        Assert.Equal(2, vm.B.MemberCount);
        Assert.Equal(100, vm.B.TotalPower);
        Assert.Equal(50, vm.B.AveragePower);
        Assert.Equal(90, vm.B.MaxPower);
        Assert.Equal(1, vm.B.TcBuckets["≤20"]);
        Assert.Equal(0, vm.B.TcBuckets["21–24"]);
        Assert.Equal(1, vm.B.TcBuckets["30+"]);
    }

    [Fact]
    public void Power_distribution_uses_ten_percent_of_max_bands()
    {
        var a = Side("AAA", 1, (1000, 30), (999, 30), (950, 30), (100, 30), (99, 30), (0, 30), (550, 30));

        var d = AllianceCompare.Build(a, a).A.PowerBands;

        Assert.Equal(10, d.Count);
        Assert.Equal(new[] { 2, 1, 0, 0, 0, 1, 0, 0, 0, 3 }, d); // 0 and 99 | 100 | 550 | 950, 999 and the max itself
    }

    [Fact]
    public void Empty_or_unknown_power_gives_nulls_and_empty_bands()
    {
        var vm = AllianceCompare.Build(Side("AAA", 1), Side("BBB", 2, (null, null)));

        Assert.Null(vm.A.TotalPower);
        Assert.Null(vm.A.AveragePower);
        Assert.Null(vm.A.MaxPower);
        Assert.All(vm.A.PowerBands, c => Assert.Equal(0, c));
        Assert.Equal(1, vm.B.MemberCount);
        Assert.Null(vm.B.MaxPower);
    }

    [Fact]
    public async Task GetAsync_maps_the_fixture_and_requests_info_and_roster()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Result = new(
            MightPulseStatus.Ok,
            TestFixtures.Load<AllianceDto>("alliance_full.json"),
            IsStale: true,
            AgeSeconds: 18042
        );

        var page = await Service(fake).GetAsync(1241, "NAM", CancellationToken.None);

        Assert.Equal(MightPulseStatus.Ok, page.Status);
        Assert.Equal(AllianceIncludes.Info | AllianceIncludes.Roster, fake.AllianceRequests.Single().Include);
        var vm = page.Model!;
        Assert.Equal("NewAgeMonarchs", vm.Name);
        Assert.Equal(125000066, vm.Aid);
        Assert.Equal(31722326581, vm.Power);
        Assert.Equal(1, vm.PowerRank);
        Assert.StartsWith("https://", vm.FlagUrl);
        Assert.NotEmpty(vm.Roster);
        Assert.Equal("KungfuQwerty", vm.Roster[0].NickName);
        Assert.Equal("134423818", vm.Roster[0].GovernorId);
        Assert.True(page.IsStale);
        Assert.Equal(18042, page.AgeSeconds);
    }

    [Fact]
    public async Task GetAsync_with_no_alliance_in_body_is_not_found()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(new AllianceDto());

        var page = await Service(fake).GetAsync(1241, "NOPE", CancellationToken.None);

        Assert.Equal(MightPulseStatus.NotFound, page.Status);
    }

    [Fact]
    public async Task CompareAsync_makes_one_call_per_side_and_gives_the_second_colour_on_collision()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));

        var page = await Service(fake).CompareAsync((1241, "NAM"), (1241, "NAM"), CancellationToken.None);

        Assert.Equal(MightPulseStatus.Ok, page.Status);
        Assert.Equal(2, fake.Alliance.Calls);
        Assert.NotEqual(page.Model!.A.ColourIndex, page.Model.B.ColourIndex);
    }

    [Fact]
    public async Task CompareAsync_surfaces_a_failing_side()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Enqueue(new(MightPulseStatus.Ok, TestFixtures.Load<AllianceDto>("alliance_full.json")));
        fake.Alliance.Returns(MightPulseStatus.NotFound);

        var page = await Service(fake).CompareAsync((1241, "NAM"), (1250, "XyZ"), CancellationToken.None);

        Assert.Equal(MightPulseStatus.NotFound, page.Status);
        Assert.Null(page.Model);
    }

    [Fact]
    public async Task CompareAsync_carries_the_second_side_when_only_it_is_still_fetching()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Enqueue(new(MightPulseStatus.Ok, TestFixtures.Load<AllianceDto>("alliance_full.json"), ResourceKey: "alliance:1241:nam"));
        fake.Alliance.Returns(MightPulseStatus.Pending);
        fake.Alliance.Result = new(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(2), ErrorCode: "fetching", ResourceKey: "alliance:1250:xyz");

        var page = await Service(fake).CompareAsync((1241, "NAM"), (1250, "XyZ"), CancellationToken.None);

        Assert.Equal(MightPulseStatus.Pending, page.Status);
        Assert.Null(page.Model);
        Assert.Equal("alliance:1250:xyz", page.ResourceKey);
        Assert.Equal("alliance:1250:xyz", page.FetchingKey); // the notice polls the side that is not ready
        Assert.Equal(TimeSpan.FromSeconds(2), page.RetryAfter);
    }

    [Fact]
    public async Task CompareAsync_carries_the_first_side_when_only_it_is_still_fetching()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Enqueue(new(MightPulseStatus.Pending, RetryAfter: TimeSpan.FromSeconds(2), ErrorCode: "fetching", ResourceKey: "alliance:1241:nam"));
        fake.Alliance.Result = new(MightPulseStatus.Ok, TestFixtures.Load<AllianceDto>("alliance_full.json"), ResourceKey: "alliance:1250:xyz");

        var page = await Service(fake).CompareAsync((1241, "NAM"), (1250, "XyZ"), CancellationToken.None);

        Assert.Equal("alliance:1241:nam", page.FetchingKey);
    }
}

public class AllianceColourTests
{
    [Fact]
    public void Index_is_deterministic_and_within_the_series()
    {
        for (long aid = 1; aid < 500; aid++)
        {
            var i = AllianceColour.Index(aid, "x");
            Assert.InRange(i, 1, AllianceColour.Count);
            Assert.Equal(i, AllianceColour.Index(aid, "other tag")); // aid wins over the tag
        }

        Assert.Equal(AllianceColour.Index(125000066, null), AllianceColour.Index(125000066, null));
    }

    [Fact]
    public void Index_spreads_consecutive_ids_over_every_colour()
    {
        var seen = Enumerable.Range(0, 70).Select(n => AllianceColour.Index(125000000 + n, null)).Distinct().Order().ToList();
        Assert.Equal(Enumerable.Range(1, AllianceColour.Count), seen);
    }

    [Fact]
    public void Missing_aid_falls_back_to_a_stable_tag_hash_that_keeps_case()
    {
        Assert.Equal(AllianceColour.Index(null, "NAM"), AllianceColour.Index(null, "NAM"));
        Assert.Equal(AllianceColour.Index(0, "NAM"), AllianceColour.Index(null, "NAM"));
        var distinct = new[] { "NAM", "nam", "Nam", "nAM", "naM", "NaM", "NAm", "ABC", "XyZ", "A&b" }
            .Select(t => AllianceColour.Index(null, t))
            .Distinct()
            .Count();
        Assert.True(distinct > 1);
        Assert.InRange(AllianceColour.Index(null, null), 1, AllianceColour.Count);
    }

    [Fact]
    public void Pair_moves_side_b_to_the_next_colour_on_collision_and_wraps()
    {
        long a = 7,
            b = 14; // same bucket
        var (ia, ib) = AllianceColour.Pair((a, "A"), (b, "B"));
        Assert.Equal(AllianceColour.Index(a, "A"), ia);
        Assert.NotEqual(ia, ib);
        Assert.Equal(ia % AllianceColour.Count + 1, ib);

        Assert.Equal(AllianceColour.Count, AllianceColour.Index(AllianceColour.Count - 1, null));
        var (_, wrapped) = AllianceColour.Pair((AllianceColour.Count - 1, null), (2 * AllianceColour.Count - 1, null));
        Assert.Equal(1, wrapped);
    }

    [Fact]
    public void Pair_leaves_distinct_colours_alone()
    {
        var (ia, ib) = AllianceColour.Pair((1, null), (2, null));
        Assert.Equal(AllianceColour.Index(1, null), ia);
        Assert.Equal(AllianceColour.Index(2, null), ib);
    }

    [Fact]
    public void CssClass_names_the_series_class()
    {
        Assert.Equal("ally-c3", AllianceColour.CssClass(3));
        Assert.Equal("ally-c1", AllianceColour.CssClass(AllianceColour.Count + 1)); // out of range wraps
    }

    [Fact]
    public void Every_series_token_is_defined_and_none_is_a_state_colour()
    {
        // Weld means stale and milestone, madder loss, sage win (the Fixed State Rule); an alliance drawn in weld
        // reads as stale. Madder and sage stay in the series by decision; weld must not come back. Wool indigo means
        // information and could not be told from woad, so it stays out too.
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        var css = File.ReadAllText(Path.Combine(dir.FullName, "Kingshot-Utils", "wwwroot", "css", "site.css"));

        for (var n = 1; n <= AllianceColour.Count; n++)
        {
            var token = System.Text.RegularExpressions.Regex.Match(css, $@"--ks-series-{n}:\s*([^;]+);");
            Assert.True(token.Success, $"--ks-series-{n} is missing");
            Assert.DoesNotContain("weld", token.Groups[1].Value);
            Assert.DoesNotContain("indigo", token.Groups[1].Value);
            Assert.Contains($".ally-c{n} {{ --ally: var(--ks-series-{n}); }}", css);
        }
    }

    [Fact]
    public void Pair_never_yields_the_same_series_token_for_any_input()
    {
        for (long a = 0; a < 60; a++)
        for (long b = 0; b < 60; b++)
        {
            var (ia, ib) = AllianceColour.Pair((a, "x"), (b, "y"));
            Assert.InRange(ia, 1, AllianceColour.SeriesCount);
            Assert.InRange(ib, 1, AllianceColour.SeriesCount);
            Assert.NotEqual(AllianceColour.SeriesToken(ia), AllianceColour.SeriesToken(ib));
        }

        foreach (var tag in new[] { "NAM", "nam", "A&b", "" })
        {
            var (ia, ib) = AllianceColour.Pair((null, tag), (null, tag));
            Assert.NotEqual(ia, ib);
        }
    }
}
