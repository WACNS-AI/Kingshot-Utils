using Kingshot_Utils.Features.GiftCodes.Sources;

namespace Kingshot_Utils.Tests.GiftCodes;

public class RobotsRulesTests
{
    private const string Token = GiftCodeFetcher.RobotsToken;

    [Fact]
    public void Disallowed_prefix_blocks_and_others_pass()
    {
        var rules = RobotsRules.Parse("User-Agent: *\nAllow: /\nDisallow: /api/\n", Token);
        Assert.False(rules.IsAllowed("/api/gift-codes"));
        Assert.True(rules.IsAllowed("/gift-codes"));
    }

    [Fact]
    public void Own_group_wins_over_star()
    {
        var rules = RobotsRules.Parse("User-agent: *\nDisallow: /\n\nUser-agent: KingshotUtils\nDisallow: /private\n", Token);
        Assert.True(rules.IsAllowed("/kingshot/codes/"));
        Assert.False(rules.IsAllowed("/private/x"));
    }

    [Fact]
    public void Longest_match_wins_and_allow_breaks_ties()
    {
        var rules = RobotsRules.Parse("User-agent: *\nDisallow: /kingshot\nAllow: /kingshot/codes\n", Token);
        Assert.True(rules.IsAllowed("/kingshot/codes/"));
        Assert.False(rules.IsAllowed("/kingshot/news"));
    }

    [Fact]
    public void Wildcards_and_anchors()
    {
        var rules = RobotsRules.Parse("User-agent: *\nDisallow: /*?s=\nDisallow: /*.pdf$\n", Token);
        Assert.False(rules.IsAllowed("/search?s=codes"));
        Assert.False(rules.IsAllowed("/files/a.pdf"));
        Assert.False(rules.IsAllowed("/files/a.pdf/b.pdf"));
        Assert.True(rules.IsAllowed("/files/a.pdf.html"));
    }

    [Fact]
    public void Empty_disallow_and_comments_allow_everything()
    {
        Assert.True(RobotsRules.Parse("# none\nUser-agent: *\nDisallow:\n", Token).IsAllowed("/anything"));
        Assert.True(RobotsRules.Parse("", Token).IsAllowed("/"));
    }
}
