using System.Net;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Kingshot_Utils.Traffic;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>TestServer has no client address; this sets one from the X-Test-Ip header, ahead of the site's pipeline.</summary>
internal sealed class TestClientIpStartupFilter : IStartupFilter
{
    public const string Header = "X-Test-Ip";

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) =>
        app =>
        {
            app.Use(
                (context, nextMiddleware) =>
                {
                    if (IPAddress.TryParse(context.Request.Headers[Header].ToString(), out var ip))
                        context.Connection.RemoteIpAddress = ip;
                    return nextMiddleware(context);
                }
            );
            next(app);
        };

    public static SiteFactory Use(SiteFactory f) =>
        f.ConfigureTestServices(s => s.AddSingleton<IStartupFilter, TestClientIpStartupFilter>());
}

public class IpBlockingTests
{
    [Theory]
    [InlineData("203.0.113.7", "203.0.113.7/32")]
    [InlineData(" 203.0.113.0/24 ", "203.0.113.0/24")]
    [InlineData("203.0.113.77/24", "203.0.113.0/24")]
    [InlineData("2001:db8::1", "2001:db8::1/128")]
    [InlineData("2001:db8::/48", "2001:db8::/48")]
    public void Parses_addresses_and_ranges(string text, string canonical)
    {
        Assert.True(IpBlockList.TryParse(text, out var net));
        Assert.Equal(canonical, net.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-ip")]
    [InlineData("203.0.113.0/33")]
    [InlineData("300.1.1.1")]
    public void Rejects_garbage(string text) => Assert.False(IpBlockList.TryParse(text, out _));

    [Fact]
    public async Task Ranges_expiry_and_refusals()
    {
        using var f = new SiteFactory();
        var list = f.Services.GetRequiredService<IpBlockList>();
        var me = IPAddress.Parse("198.51.100.9");

        Assert.Equal(IpBlockError.None, await list.AddAsync("203.0.113.0/24", "spam", null, null, me));
        Assert.Equal(IpBlockError.None, await list.AddAsync("192.0.2.5", null, DateTime.UtcNow.AddMinutes(-1).AddDays(1), null, me));
        Assert.Equal(IpBlockError.Duplicate, await list.AddAsync("203.0.113.9/24", null, null, null, me));
        Assert.Equal(IpBlockError.Loopback, await list.AddAsync("127.0.0.0/8", null, null, null, me));
        Assert.Equal(IpBlockError.Loopback, await list.AddAsync("::1", null, null, null, me));
        Assert.Equal(IpBlockError.OwnAddress, await list.AddAsync("198.51.100.0/24", null, null, null, me));
        Assert.Equal(IpBlockError.Invalid, await list.AddAsync("nope", null, null, null, me));
        Assert.Equal(IpBlockError.ExpiryInPast, await list.AddAsync("192.0.2.6", null, DateTime.UtcNow.AddDays(-1), null, me));
        Assert.Equal(IpBlockError.ReasonTooLong, await list.AddAsync("192.0.2.7", new string('x', 201), null, null, me));

        Assert.True(list.IsBlocked(IPAddress.Parse("203.0.113.200")));
        Assert.True(list.IsBlocked(IPAddress.Parse("::ffff:203.0.113.1"))); // IPv4-mapped
        Assert.True(list.IsBlocked(IPAddress.Parse("192.0.2.5")));
        Assert.False(list.IsBlocked(IPAddress.Parse("192.0.2.6")));
        Assert.False(list.IsBlocked(IPAddress.Loopback));
        Assert.False(list.IsBlocked(me));

        var blocks = await list.ListAsync();
        Assert.Equal(2, blocks.Count);
        Assert.True(await list.RemoveAsync(blocks.Single(b => b.Network == "203.0.113.0/24").Id));
        Assert.False(list.IsBlocked(IPAddress.Parse("203.0.113.200")));
    }

    [Fact]
    public async Task Blocked_client_gets_a_403_page_and_is_still_logged()
    {
        using var f = TestClientIpStartupFilter.Use(new SiteFactory());
        await f.Services.GetRequiredService<IpBlockList>().AddAsync("203.0.113.0/24", null, null, null, null);
        var client = f.CreateClient();

        async Task<HttpResponseMessage> From(string ip)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, "/privacy");
            req.Headers.Add(TestClientIpStartupFilter.Header, ip);
            return await client.SendAsync(req);
        }

        var blocked = await From("203.0.113.50");
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        var body = await blocked.Content.ReadAsStringAsync();
        Assert.Contains("data-ip-blocked", body);
        Assert.Contains(IpBlockMiddleware.DefaultMessage, body);

        Assert.Equal(HttpStatusCode.OK, (await From("198.51.100.1")).StatusCode);

        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await settings.SaveAsync((await settings.GetAsync()) with { IpBlockMessage = "Go away <b>now</b>" });
        var custom = await (await From("203.0.113.50")).Content.ReadAsStringAsync();
        Assert.Contains("Go away &lt;b&gt;now&lt;/b&gt;", custom);

        await f.Services.GetRequiredService<RequestLogWriter>().FlushAsync();
        var rows = (
            await f
                .Services.GetRequiredService<TrafficStats>()
                .RowsAsync(new TrafficQuery(DateTime.UtcNow.AddHours(-1), DateTime.UtcNow.AddHours(1), Ip: "203.0.113.50"))
        ).Rows;
        Assert.All(rows, r => Assert.Equal(403, r.Status));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public async Task Blocking_page_adds_removes_and_saves_the_message()
    {
        using var f = new SiteFactory();
        Assert.NotEqual(HttpStatusCode.OK, (await new AdminSession(f).GetAsync("/admin/blocking")).StatusCode);
        var admin = await AdminSession.SignedInAsync(f);

        var prefill = await (await admin.GetAsync("/admin/blocking?ip=203.0.113.7")).Content.ReadAsStringAsync();
        Assert.Contains("value=\"203.0.113.7\"", prefill);

        var added = await admin.PostFormAsync(
            "/admin/blocking",
            "/admin/blocking/add",
            new() { ["network"] = "203.0.113.7", ["reason"] = "scraper" }
        );
        Assert.Contains("done=added", added.Headers.Location!.OriginalString);
        var bad = await admin.PostFormAsync("/admin/blocking", "/admin/blocking/add", new() { ["network"] = "203.0.113.7" });
        Assert.Contains("error=Duplicate", bad.Headers.Location!.OriginalString);

        var html = await (await admin.GetAsync("/admin/blocking")).Content.ReadAsStringAsync();
        Assert.Contains("data-block=\"203.0.113.7/32\"", html);

        var id = (await f.Services.GetRequiredService<IpBlockList>().ListAsync()).Single().Id;
        var removed = await admin.PostFormAsync("/admin/blocking", $"/admin/blocking/{id}/remove", new());
        Assert.Contains("done=removed", removed.Headers.Location!.OriginalString);
        Assert.Empty(await f.Services.GetRequiredService<IpBlockList>().ListAsync());

        var saved = await admin.PostFormAsync("/admin/blocking", "/admin/blocking/message", new() { ["message"] = "Blocked." });
        Assert.Contains("done=saved", saved.Headers.Location!.OriginalString);
        Assert.Equal("Blocked.", (await f.Services.GetRequiredService<ISiteSettingsService>().GetAsync()).IpBlockMessage);
    }
}
