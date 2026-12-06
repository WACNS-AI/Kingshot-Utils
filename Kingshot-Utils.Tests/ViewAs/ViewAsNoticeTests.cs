using Kingshot_Utils.Features.ViewAs;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>The user is told, on their own account page, that the owner viewed it (unless the owner turned that off).</summary>
public class ViewAsNoticeTests
{
    private static Task<UserSession> TargetAsync(SiteFactory f) =>
        UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "target-g", name: UserName));

    [Fact]
    public async Task The_notice_shows_after_a_view_with_the_date_and_stays_off_before_one()
    {
        using var f = NewFactory();
        var user = await TargetAsync(f);
        var owner = await OwnerAsync(f);

        Assert.DoesNotContain("data-account-viewed", await PageAsync(user, "/account"));
        Assert.Null(await f.Services.GetRequiredService<ViewAsStore>().LastViewedAsync(user.UserId!.Value));

        await StartOkAsync(owner, user.UserId!.Value);
        var html = await PageAsync(user, "/account");
        Assert.Contains("data-account-viewed", html);
        Assert.Contains("The site owner viewed your account on", html);
        Assert.Contains($"<time datetime=\"{DateTime.UtcNow:yyyy-MM-dd}", html);
        Assert.NotNull(await f.Services.GetRequiredService<ViewAsStore>().LastViewedAsync(user.UserId!.Value));
    }

    [Fact]
    public async Task The_notice_is_hidden_when_the_setting_is_off_and_back_when_it_is_on_again()
    {
        using var f = NewFactory();
        var user = await TargetAsync(f);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, user.UserId!.Value);

        await SaveSettingsAsync(f, s => s with { ViewAsNotifyUser = false });
        Assert.DoesNotContain("data-account-viewed", await PageAsync(user, "/account"));

        await SaveSettingsAsync(f, s => s with { ViewAsNotifyUser = true });
        Assert.Contains("data-account-viewed", await PageAsync(user, "/account"));
    }

    [Fact]
    public async Task The_notice_reads_in_arabic()
    {
        using var f = NewFactory();
        var user = await TargetAsync(f);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, user.UserId!.Value);
        user.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");

        var html = await PageAsync(user, "/account");
        Assert.Contains("اطّلع مالك الموقع على حسابك بتاريخ", html);
        Assert.Contains("dir=\"rtl\"", html);
    }
}
