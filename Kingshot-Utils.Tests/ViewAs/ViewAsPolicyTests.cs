using Microsoft.AspNetCore.Http;
using Kingshot_Utils.Features.ViewAs;

namespace Kingshot_Utils.Tests.ViewAs;

public class ViewAsPolicyTests
{
    private static ViewAsBlock Check(string method, string path, ViewAsMode mode) => ViewAsPolicy.Check(method, path, null, mode);

    [Theory]
    [InlineData("/admin")]
    [InlineData("/admin/users")]
    [InlineData("/ADMIN/Users")]
    [InlineData("/admin/")]
    [InlineData("//admin//users")]
    [InlineData("/admin/users/5/view-as")]
    [InlineData("/signin")]
    [InlineData("/signin/Google")]
    [InlineData("/signin/callback")]
    [InlineData("/account/link/Discord")]
    [InlineData("/account/unlink/Google")]
    [InlineData("/account/primary-email/Google")]
    [InlineData("/account/password/change")]
    [InlineData("/account/password/remove")]
    [InlineData("/account/set-password/abc123")]
    [InlineData("/signin/password")]
    [InlineData("/Signin/Password/New")]
    [InlineData("/account/delete")]
    [InlineData("/account/claim")]
    [InlineData("/account/claim/4/withdraw")]
    [InlineData("/privacy/delete-data")]
    [InlineData("/privacy/remove-player")]
    [InlineData("/plans")]
    public void Never_available_paths_are_refused_in_both_modes_and_for_every_method(string path)
    {
        foreach (var mode in new[] { ViewAsMode.ReadOnly, ViewAsMode.Full })
        {
            foreach (var method in new[] { "GET", "HEAD", "POST", "PUT", "DELETE" })
                Assert.Equal(ViewAsBlock.Forbidden, Check(method, path, mode));
        }
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/account")]
    [InlineData("/administrator")] // a whole segment is matched, not a prefix of letters
    [InlineData("/signinx")]
    [InlineData("/account/claimed")]
    [InlineData("/plansxyz")]
    [InlineData("/gift-codes/me")]
    [InlineData("/privacy")]
    public void Other_paths_are_not_on_the_never_list(string path)
    {
        Assert.Equal(ViewAsBlock.None, Check("GET", path, ViewAsMode.ReadOnly));
        Assert.Equal(ViewAsBlock.None, Check("GET", path, ViewAsMode.Full));
    }

    [Theory]
    [InlineData("POST", "/home/claim")]
    [InlineData("POST", "/account/home")]
    [InlineData("POST", "/theme")]
    [InlineData("PUT", "/anything")]
    [InlineData("PATCH", "/anything")]
    [InlineData("DELETE", "/anything")]
    [InlineData("POST", "/sign-ups/abc")]
    public void Read_only_refuses_every_unsafe_method_and_full_access_allows_it(string method, string path)
    {
        Assert.Equal(ViewAsBlock.ReadOnly, Check(method, path, ViewAsMode.ReadOnly));
        Assert.Equal(ViewAsBlock.None, Check(method, path, ViewAsMode.Full));
    }

    [Theory]
    [InlineData("GET")]
    [InlineData("HEAD")]
    public void Read_only_serves_safe_methods(string method) =>
        Assert.Equal(ViewAsBlock.None, Check(method, "/gift-codes", ViewAsMode.ReadOnly));

    [Theory]
    [InlineData("/view-as/stop")]
    [InlineData("/signout")]
    [InlineData("/language/set")]
    [InlineData("/appearance/forget")]
    public void Read_only_still_serves_stop_sign_out_and_the_language_switch_by_post(string path)
    {
        Assert.Equal(ViewAsBlock.None, Check("POST", path, ViewAsMode.ReadOnly));
        Assert.Equal(ViewAsBlock.ReadOnly, Check("PUT", path, ViewAsMode.ReadOnly)); // only POST is excused
    }

    [Fact]
    public void Never_list_matches_the_documented_prefixes() =>
        Assert.Equal(
            ["/admin", "/signin", "/account/link", "/account/unlink", "/account/primary-email", "/account/password", "/account/set-password", "/account/delete", "/account/claim", "/privacy/delete-data", "/privacy/remove-player", "/plans"],
            ViewAsPolicy.NeverPrefixes
        );

    [Fact]
    public void Normalize_collapses_slashes_and_handles_empty()
    {
        Assert.Equal("/", ViewAsPolicy.Normalize(null));
        Assert.Equal("/", ViewAsPolicy.Normalize(""));
        Assert.Equal("/a/b", ViewAsPolicy.Normalize("//a///b/"));
    }

    [Theory]
    [InlineData("POST", "/account/password")]
    [InlineData("POST", "/account/email")]
    [InlineData("PUT", "/account")]
    [InlineData("POST", "/Account/Something-New/")]
    public void Unsafe_requests_under_the_account_area_fail_closed_in_both_modes(string method, string path)
    {
        Assert.Equal(ViewAsBlock.Forbidden, Check(method, path, ViewAsMode.Full));
        Assert.Equal(ViewAsBlock.Forbidden, Check(method, path, ViewAsMode.ReadOnly));
    }

    [Theory]
    [InlineData("/account/home")]
    [InlineData("/account/player")]
    [InlineData("/ACCOUNT/home/")]
    public void Full_access_still_serves_the_listed_account_writes(string path)
    {
        Assert.Equal(ViewAsBlock.None, Check("POST", path, ViewAsMode.Full));
        Assert.Equal(ViewAsBlock.ReadOnly, Check("POST", path, ViewAsMode.ReadOnly));
    }

    private static Endpoint WithAuthorize(Microsoft.AspNetCore.Authorization.AuthorizeAttribute a) =>
        new(null, new EndpointMetadataCollection(a), "test");

    [Theory]
    [InlineData("Owner", null)]
    [InlineData("SomeFuturePolicy", null)]
    [InlineData(null, "Admin")]
    [InlineData(null, "User, Admin")]
    public void An_endpoint_guarded_by_any_named_policy_or_the_admin_scheme_is_refused(string? policy, string? schemes)
    {
        var endpoint = WithAuthorize(new() { Policy = policy, AuthenticationSchemes = schemes });
        Assert.Equal(ViewAsBlock.Forbidden, ViewAsPolicy.Check("GET", "/somewhere", endpoint, ViewAsMode.Full));
    }

    [Theory]
    [InlineData("SiteAccess", null)]
    [InlineData(null, "User")]
    [InlineData(null, null)]
    public void The_site_policy_and_the_user_scheme_are_not_refused(string? policy, string? schemes)
    {
        var endpoint = WithAuthorize(new() { Policy = policy, AuthenticationSchemes = schemes });
        Assert.Equal(ViewAsBlock.None, ViewAsPolicy.Check("GET", "/somewhere", endpoint, ViewAsMode.Full));
    }
}
