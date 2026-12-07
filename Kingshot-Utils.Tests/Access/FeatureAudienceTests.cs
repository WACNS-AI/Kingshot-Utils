using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Tests.Access;

/// <summary>The audience grammar (S1-3, section 6.2): parsing needs no database.</summary>
public class FeatureAudienceTests
{
    [Theory]
    [InlineData("off", AudienceLevel.Off, null)]
    [InlineData("owner", AudienceLevel.Owner, null)]
    [InlineData("officer", AudienceLevel.Officer, null)]
    [InlineData("verified", AudienceLevel.Verified, null)]
    [InlineData("signed-in", AudienceLevel.SignedIn, null)]
    [InlineData("preview", AudienceLevel.Preview, null)]
    [InlineData("everyone", AudienceLevel.Everyone, null)]
    [InlineData("verified|plan:supporter", AudienceLevel.Verified, "supporter")]
    [InlineData("signed-in|plan:a_b-9", AudienceLevel.SignedIn, "a_b-9")]
    [InlineData("everyone|plan:supporter", AudienceLevel.Everyone, "supporter")]
    public void Valid_forms_parse(string text, AudienceLevel level, string? plan)
    {
        Assert.True(FeatureAudience.TryParse(text, out var a));
        Assert.Equal(level, a.Level);
        Assert.Equal(plan, a.PlanKey);
        Assert.False(a.Legacy);
        Assert.Equal(text, a.Canonical);
    }

    [Fact]
    public void A_bare_plan_is_owner_plus_that_plan()
    {
        Assert.True(FeatureAudience.TryParse("plan:supporter", out var a));
        Assert.Equal(AudienceLevel.Owner, a.Level);
        Assert.Equal("supporter", a.PlanKey);
        Assert.True(a.Legacy);
        Assert.Equal("plan:supporter", a.Canonical);
        Assert.Equal("plan:supporter", Audiences.Compose(AudienceLevel.Owner, "supporter"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("Everyone")]
    [InlineData("everyone ")]
    [InlineData("anyone")]
    [InlineData("plan:")]
    [InlineData("plan:Supporter")]
    [InlineData("plan:a b")]
    [InlineData("off|plan:supporter")]
    [InlineData("owner|plan:supporter")]
    [InlineData("verified|")]
    [InlineData("verified|plan:")]
    [InlineData("verified|supporter")]
    [InlineData("verified|plan:a|plan:b")]
    [InlineData("|plan:supporter")]
    public void Invalid_forms_do_not_parse_and_fail_closed(string? text)
    {
        Assert.False(FeatureAudience.TryParse(text, out _));
        Assert.Equal(FeatureAudience.OwnerOnly, FeatureAudience.ParseOrOwner(text));
    }

    [Fact]
    public void Length_is_capped_at_120()
    {
        var ok = "verified|plan:" + new string('a', 106); // exactly 120
        Assert.Equal(120, ok.Length);
        Assert.True(FeatureAudience.TryParse(ok, out _));
        Assert.False(FeatureAudience.TryParse(ok + "a", out _));
    }

    [Fact]
    public void Compose_round_trips_every_level()
    {
        foreach (var level in Enum.GetValues<AudienceLevel>())
        {
            var text = Audiences.Compose(level, null);
            Assert.True(FeatureAudience.TryParse(text, out var a));
            Assert.Equal(level, a.Level);
        }
    }
}
