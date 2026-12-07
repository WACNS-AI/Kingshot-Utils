using System.Net;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.V2;

/// <summary>The owner data pages (api accounts, crawler, data, history, keys, reset, usage) sit in the v2 owner shell and use only v2 components.</summary>
public class AdminDataPagesTests
{
    [Theory]
    [InlineData("/admin/api-accounts")]
    [InlineData("/admin/crawler")]
    [InlineData("/admin/data")]
    [InlineData("/admin/data/reset")]
    [InlineData("/admin/history")]
    [InlineData("/admin/keys")]
    [InlineData("/admin/usage")]
    public async Task Data_pages_render_in_the_owner_shell_with_v2_markup_only(string path)
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync(path);
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("class=\"k-adm-main", html);
        Assert.Contains("class=\"k-page-title\"", html);
        Assert.Contains("k-ad-panes", html);
        Assert.Contains("data-admin-nav=\"", html); // the owner menu names this page
        Assert.DoesNotMatch(@"class=""[^""]*(?<![\w-])kc-", html);
        Assert.DoesNotContain("class=\"admin\"", html);
        Assert.DoesNotContain("admin-flash", html);
        Assert.DoesNotMatch("class=\"[^\"]*\bdata-status(-[a-z]+)?\b", html); // those classes are styled only by the old stylesheet
    }
}
