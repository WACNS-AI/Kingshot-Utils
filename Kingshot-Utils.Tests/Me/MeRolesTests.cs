using Kingshot_Utils.Features.Me;

namespace Kingshot_Utils.Tests.Me;

/// <summary>Role parsing, the settings lists and the pure Me types (no database).</summary>
public sealed class MeRolesTests
{
    [Theory]
    [InlineData("R4", null, AllianceRole.R4)]
    [InlineData("r5", null, AllianceRole.R5)]
    [InlineData(" R1 ", 9, AllianceRole.R1)]
    [InlineData(null, 5, AllianceRole.R5)]
    [InlineData("", 3, AllianceRole.R3)]
    [InlineData("Leader", 4, AllianceRole.R4)]
    [InlineData(null, 9, AllianceRole.Unknown)]
    [InlineData("R6", 0, AllianceRole.Unknown)]
    [InlineData(null, null, AllianceRole.Unknown)]
    public void Label_first_then_a_raw_rank_of_1_to_5(string? label, int? rank, AllianceRole expected) =>
        Assert.Equal(expected, MeRoles.Parse(label, rank));

    [Fact]
    public void Rank_map_overrides_the_raw_number()
    {
        var map = MeRoles.ParseRankMap("9=R5, 8=r4; bad, 7=R9, x=R1");
        Assert.Equal(2, map.Count);
        Assert.Equal(AllianceRole.R5, MeRoles.Parse(null, 9, map));
        Assert.Equal(AllianceRole.R4, MeRoles.Parse("R1", 8, map));
        Assert.Equal(AllianceRole.R2, MeRoles.Parse(null, 2, map)); // not in the map: normal rules
        Assert.Equal(AllianceRole.Unknown, MeRoles.Parse(null, 9));
    }

    [Fact]
    public void Rank_map_and_method_lists_validate()
    {
        Assert.True(MeRoles.IsValidRankMap(null));
        Assert.True(MeRoles.IsValidRankMap(""));
        Assert.True(MeRoles.IsValidRankMap("9=R5,8=R4"));
        Assert.False(MeRoles.IsValidRankMap("9=R5,nonsense"));
        Assert.False(MeRoles.IsValidRankMap("9=R7"));

        Assert.True(MeRoles.IsValidMethods("claim,rename-code,owner"));
        Assert.True(MeRoles.IsValidMethods(""));
        Assert.False(MeRoles.IsValidMethods("claim,telepathy"));
        Assert.Equal(["claim", "owner"], MeRoles.ParseMethods(" Claim ; owner,bogus").OrderBy(x => x));
    }

    [Fact]
    public void Anonymous_context_is_empty_english_utc()
    {
        var me = MeContext.Anonymous;
        Assert.Equal(MeVisitor.Anonymous, me.Visitor);
        Assert.Equal(VerificationLevel.None, me.Level);
        Assert.Null(me.UserId);
        Assert.Null(me.Governor);
        Assert.Empty(me.Governors);
        Assert.Equal(AllianceRole.Unknown, me.Role);
        Assert.Equal("en", me.Culture);
        Assert.Equal("UTC", me.TimeZoneId);
        Assert.False(me.DataStale);
        Assert.False(me.IsSignedIn);
    }

    [Fact]
    public void Prefill_and_chip_follow_the_context_and_hide_an_opted_out_player()
    {
        var gov = new MeGovernor("123", 9, "Ada", null, 2585, 1000, 30, false, DateTimeOffset.UtcNow);
        var me = MeContext.Anonymous with
        {
            Visitor = MeVisitor.User,
            UserId = 1,
            DisplayName = "Ada Lovelace",
            Level = VerificationLevel.Verified,
            Governor = gov,
            Alliance = new MeAlliance(7, 2585, "TAG", "Tag Alliance"),
        };
        Assert.Equal(new MePrefill("123", "Ada", 2585, "TAG"), MePrefill.For(me));
        Assert.Equal(new MeChip("Ada Lovelace", null, VerificationLevel.Verified, "TAG", true), MeChip.For(me));

        var opted = me with { Governor = gov with { OptedOut = true, Nickname = null, Kid = null }, Alliance = null };
        Assert.Equal(new MePrefill("123", null, null, null), MePrefill.For(opted));
        Assert.Equal(MePrefill.Empty, MePrefill.For(MeContext.Anonymous));
    }

    [Fact]
    public void Snapshot_cache_expires_and_ignores_a_copy_built_across_an_invalidation()
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var cache = new MeSnapshotCache(clock);
        var snap = new MeSnapshot(VerificationLevel.None, null, null, null, AllianceRole.Unknown, null, null, null);

        var epoch = cache.Epoch;
        cache.Set(1, snap, TimeSpan.FromSeconds(60), epoch);
        Assert.True(cache.TryGet(1, out _));
        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.False(cache.TryGet(1, out _));

        // A reader that started before the invalidation must not store what it read.
        epoch = cache.Epoch;
        cache.Invalidate(1);
        cache.Set(1, snap, TimeSpan.FromSeconds(60), epoch);
        Assert.False(cache.TryGet(1, out _));

        cache.Set(1, snap, TimeSpan.FromSeconds(60), cache.Epoch);
        cache.Set(2, snap, TimeSpan.FromSeconds(60), cache.Epoch);
        cache.Invalidate(1);
        Assert.False(cache.TryGet(1, out _));
        Assert.True(cache.TryGet(2, out _));
        cache.Clear();
        Assert.False(cache.TryGet(2, out _));

        cache.Set(3, snap, TimeSpan.Zero, cache.Epoch); // lifetime 0 = off
        Assert.False(cache.TryGet(3, out _));
    }

    [Fact]
    public async Task An_invalidation_racing_a_set_never_leaves_a_stale_snapshot()
    {
        var cache = new MeSnapshotCache(TimeProvider.System);
        var snap = new MeSnapshot(VerificationLevel.None, null, null, null, AllianceRole.Unknown, null, null, null);
        for (var i = 0; i < 3000; i++)
        {
            var epoch = cache.Epoch; // read before building, as the accessor does
            var gate = new Barrier(2);
            var set = Task.Run(() =>
            {
                gate.SignalAndWait();
                cache.Set(7, snap, TimeSpan.FromMinutes(1), epoch);
            });
            var drop = Task.Run(() =>
            {
                gate.SignalAndWait();
                cache.Invalidate(7);
            });
            await Task.WhenAll(set, drop);
            Assert.False(cache.TryGet(7, out _), $"stale snapshot survived an invalidation (iteration {i})");
        }
    }
}
