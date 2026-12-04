using System.Net;
using System.Security.Claims;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Accounts;
using Microsoft.AspNetCore.Http;

namespace Kingshot_Utils.Tests.Access;

/// <summary>Who counts as one visitor for the lane's per-visitor cap: the rate limiter's address, the account for a signed-in visitor, nobody for the owner.</summary>
public class VisitorKeyTests
{
    private static DefaultHttpContext Request(string? ip, ClaimsPrincipal? user = null)
    {
        var http = new DefaultHttpContext();
        http.Connection.RemoteIpAddress = ip is null ? null : IPAddress.Parse(ip);
        if (user is not null)
            http.User = user;
        return http;
    }

    private static ClaimsPrincipal SignedIn(long id, params string[] roles)
    {
        var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, id.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
    }

    [Fact]
    public void An_anonymous_visitor_is_keyed_by_the_address_the_rate_limiter_uses()
    {
        var http = Request("203.0.113.9");

        Assert.Equal("ip:203.0.113.9", VisitorKey.For(http));
        Assert.Equal("203.0.113.9", VisitorKey.Address(http));
        Assert.Equal("ip:unknown", VisitorKey.For(Request(null)));
    }

    [Fact]
    public void A_header_the_visitor_sends_does_not_change_the_key()
    {
        var http = Request("203.0.113.9");
        http.Request.Headers["X-Forwarded-For"] = "198.51.100.77";
        http.Request.Headers["X-Real-IP"] = "198.51.100.78";
        http.Request.Headers["User-Agent"] = "anything";

        Assert.Equal("ip:203.0.113.9", VisitorKey.For(http));
    }

    [Fact]
    public void A_signed_in_visitor_is_keyed_by_account_not_address()
    {
        var one = VisitorKey.For(Request("203.0.113.9", SignedIn(7)));
        var two = VisitorKey.For(Request("203.0.113.9", SignedIn(8)));
        var oneElsewhere = VisitorKey.For(Request("198.51.100.1", SignedIn(7)));

        Assert.Equal("user:7", one);
        Assert.NotEqual(one, two); // two people behind one address do not share a cap
        Assert.Equal(one, oneElsewhere);
    }

    [Fact]
    public void The_owner_and_a_call_with_no_request_have_no_cap()
    {
        Assert.Null(VisitorKey.For(Request("203.0.113.9", SignedIn(1, Roles.Owner))));
        Assert.Null(VisitorKey.For(null));
    }
}
