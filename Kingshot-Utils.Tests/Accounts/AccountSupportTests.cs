using System.Security.Claims;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Admin;

namespace Kingshot_Utils.Tests.Accounts;

public class AccountSupportTests
{
    private static UserAccount User(string? avatar = null, params string[] roles) =>
        new(7, "Ada", avatar, null, false, "stamp-1", DateTime.UtcNow, null, null, roles, []);

    [Theory]
    [InlineData("https://cdn.example.com/a.png", "https://cdn.example.com/a.png")]
    [InlineData("  https://cdn.example.com/a.png  ", "https://cdn.example.com/a.png")]
    [InlineData("http://cdn.example.com/a.png", null)]
    [InlineData("//cdn.example.com/a.png", null)]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("data:image/png;base64,AAAA", null)]
    [InlineData("/relative.png", null)]
    [InlineData("https://user:pw@cdn.example.com/a.png", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Avatar_url_must_be_absolute_https(string? input, string? expected) => Assert.Equal(expected, AvatarUrl.Safe(input));

    [Fact]
    public void Avatar_url_over_the_length_cap_is_dropped() =>
        Assert.Null(AvatarUrl.Safe("https://cdn.example.com/" + new string('a', AvatarUrl.MaxLength)));

    [Theory]
    [InlineData("ada", "A")]
    [InlineData("  سارة", "س")]
    [InlineData("\U0001F600 ada", "\U0001F600")]
    [InlineData("", "?")]
    [InlineData(null, "?")]
    public void Initial_takes_the_first_text_element(string? name, string expected) => Assert.Equal(expected, AvatarUrl.Initial(name));

    [Fact]
    public void User_principal_carries_the_documented_claims()
    {
        var p = UserSignIn.CreatePrincipal(User("https://cdn.example.com/a.png", "user", "owner"));
        Assert.Equal("7", p.FindFirstValue(ClaimTypes.NameIdentifier));
        Assert.Equal("Ada", p.Identity!.Name);
        Assert.Equal("stamp-1", p.FindFirstValue("stamp"));
        Assert.Equal(["owner", "user"], p.FindAll(ClaimTypes.Role).Select(c => c.Value).Order().ToArray());
        Assert.Equal("https://cdn.example.com/a.png", p.FindFirstValue("avatar"));
        Assert.Equal(AuthSchemes.User, p.Identity.AuthenticationType);
    }

    [Fact]
    public void User_principal_leaves_out_an_unsafe_avatar() =>
        Assert.Null(UserSignIn.CreatePrincipal(User("http://insecure.example/a.png", "user")).FindFirst("avatar"));

    [Fact]
    public void Visitor_from_a_user_cookie()
    {
        var v = new CurrentVisitor(UserSignIn.CreatePrincipal(User(null, "user")));
        Assert.True(v.IsSignedIn);
        Assert.Equal(7, v.UserId);
        Assert.False(v.IsOwner);
        Assert.Equal(["user"], v.Roles);
        Assert.Equal("Ada", v.DisplayName);
    }

    [Fact]
    public void Visitor_with_the_owner_role_is_owner()
    {
        var v = new CurrentVisitor(UserSignIn.CreatePrincipal(User(null, "user", "owner")));
        Assert.True(v.IsOwner);
    }

    [Fact]
    public void Admin_cookie_counts_as_owner_without_a_user_id()
    {
        var admin = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Name, "owner")], AdminAuth.Scheme));
        var v = new CurrentVisitor(admin);
        Assert.True(v.IsSignedIn);
        Assert.True(v.IsOwner);
        Assert.Null(v.UserId);
    }

    [Fact]
    public void Anonymous_visitor_is_nobody()
    {
        foreach (var v in new[] { new CurrentVisitor(null), new CurrentVisitor(new ClaimsPrincipal(new ClaimsIdentity())) })
        {
            Assert.False(v.IsSignedIn);
            Assert.False(v.IsOwner);
            Assert.Null(v.UserId);
            Assert.Empty(v.Roles);
        }
    }
}
