using Kingshot_Utils.Features.Plans;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Accounts.SignInFlowTests;

namespace Kingshot_Utils.Tests.Accounts;

public class PlansPageRedesignTests
{
    private static SiteFactory NewFactory() => TestSignInStartupFilter.UseTestSignIn(new SiteFactory());

    private static async Task<string> Body(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    /// <summary>The markup of the card for one plan key, up to its closing li.</summary>
    private static string Card(string html, string planKey)
    {
        var marker = html.IndexOf($"data-plan=\"{planKey}\"", StringComparison.Ordinal);
        Assert.True(marker >= 0, $"no card for {planKey}");
        var start = html.LastIndexOf("<li", marker, StringComparison.Ordinal);
        return html[start..html.IndexOf("</li>", marker, StringComparison.Ordinal)];
    }

    [Fact]
    public async Task Plans_are_cards_with_a_hero()
    {
        using var f = NewFactory();
        var html = await Body(await new UserSession(f).GetAsync("/plans"));

        Assert.Contains("k-page-header", html);
        Assert.Contains("k-plans", html);
        Assert.Single(html.Split("data-plan=\"free\"", StringSplitOptions.None).Skip(1));
        Assert.Contains("data-plan-wait", html);
        Assert.Contains("data-plan-allowance", html);
    }

    [Fact]
    public async Task Perks_are_folds()
    {
        using var f = NewFactory();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.heroes-gear", "plan:supporter");
        var html = await Body(await new UserSession(f).GetAsync("/plans"));

        var supporter = Card(html, "supporter");
        Assert.Contains("<details id=\"plan-perks-supporter\" class=\"k-fold\"", supporter);
        Assert.Contains("data-perk=\"player.heroes-gear\"", supporter);
        var details = supporter[supporter.IndexOf("<details", StringComparison.Ordinal)..];
        details = details[..details.IndexOf('>')];
        Assert.DoesNotContain(" open", details);
    }

    [Fact]
    public async Task Perks_fold_is_open_only_for_the_visitors_own_plan()
    {
        using var f = NewFactory();
        await f.Services.GetRequiredService<FeatureAccessStore>().SaveAsync("player.heroes-gear", "plan:supporter");
        var s = await UserSession.SignedInAsync(f, Id("Google", "perks-user"));
        var plans = f.Services.GetRequiredService<PlanService>();
        await plans.AssignAsync(s.UserId!.Value, (await plans.ListAsync())[1].Id, null, null, null);

        var html = await Body(await s.GetAsync("/plans"));
        var details = Card(html, "supporter");
        details = details[details.IndexOf("<details", StringComparison.Ordinal)..];
        Assert.Contains(" open", details[..details.IndexOf('>')]);

        var free = Card(html, "free");
        if (free.Contains("<details", StringComparison.Ordinal))
        {
            var freeDetails = free[free.IndexOf("<details", StringComparison.Ordinal)..];
            Assert.DoesNotContain(" open", freeDetails[..freeDetails.IndexOf('>')]);
        }
    }

    [Fact]
    public async Task Current_plan_is_highlighted()
    {
        using var f = NewFactory();
        var s = await UserSession.SignedInAsync(f, Id("Google", "current-user"));
        var plans = f.Services.GetRequiredService<PlanService>();
        await plans.AssignAsync(s.UserId!.Value, (await plans.ListAsync())[1].Id, null, null, null);

        var html = await Body(await s.GetAsync("/plans"));
        var supporter = Card(html, "supporter");
        Assert.Contains("k-plan--current", supporter);
        Assert.Contains("data-plan-current", supporter);

        var free = Card(html, "free");
        Assert.DoesNotContain("k-plan--current", free);
        Assert.DoesNotContain("data-plan-current", free);
    }

    [Fact]
    public async Task Signed_out_sees_hint()
    {
        using var f = NewFactory();
        var html = await Body(await new UserSession(f).GetAsync("/plans"));

        Assert.Contains("Sign in to see which plan you are on.", html);
    }

    [Fact]
    public async Task Paid_plans_stay_disabled()
    {
        using var f = NewFactory();
        var html = await Body(await new UserSession(f).GetAsync("/plans"));

        var marker = html.IndexOf("data-plan-soon", StringComparison.Ordinal);
        Assert.True(marker >= 0, "no coming-soon button");
        var tag = html[html.LastIndexOf('<', marker)..];
        Assert.Contains("disabled", tag[..tag.IndexOf('>')]);
    }
}
