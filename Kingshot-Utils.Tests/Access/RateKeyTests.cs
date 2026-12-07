using System.Net;
using System.Security.Claims;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Plans;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Access;

/// <summary>The rate key reads the principal and the in-memory plan snapshot only (no database).</summary>
public class RateKeyTests
{
    private static readonly DateTime T0 = new(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);

    private static (PlanRateSnapshot Snapshot, FakeTimeProvider Time) Snapshot(int defaultPercent, params (long, int, DateTime, DateTime?)[] users)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(T0));
        var snapshot = new PlanRateSnapshot(null!, time, NullLogger<PlanRateSnapshot>.Instance);
        snapshot.Seed(defaultPercent, users);
        return (snapshot, time);
    }

    private static DefaultHttpContext Request(PlanRateSnapshot? snapshot, string? ip, long? userId = null, params string[] roles)
    {
        var http = new DefaultHttpContext();
        var services = new ServiceCollection();
        if (snapshot is not null)
            services.AddSingleton(snapshot);
        http.RequestServices = services.BuildServiceProvider();
        http.Connection.RemoteIpAddress = ip is null ? null : IPAddress.Parse(ip);
        if (userId is { } id)
        {
            var claims = new List<Claim> { new(ClaimTypes.NameIdentifier, id.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
            claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
            http.User = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
        }
        return http;
    }

    [Fact]
    public void An_anonymous_visitor_is_keyed_by_address_at_the_neutral_multiplier()
    {
        var (snapshot, _) = Snapshot(100);
        var key = RateKeys.For(Request(snapshot, "203.0.113.9"));

        Assert.Equal(new RateKey("ip:203.0.113.9", false, "203.0.113.9", 100), key);
    }

    [Fact]
    public void A_signed_in_user_is_keyed_by_account_with_the_plan_multiplier()
    {
        var (snapshot, _) = Snapshot(100, (7, 200, T0.AddDays(-1), null));
        var key = RateKeys.For(Request(snapshot, "203.0.113.9", 7));

        Assert.Equal(new RateKey("u:7", true, "203.0.113.9", 200), key);
    }

    [Fact]
    public void A_user_without_an_assignment_gets_the_default_plans_multiplier()
    {
        var (snapshot, _) = Snapshot(100, (7, 200, T0.AddDays(-1), null));

        Assert.Equal(100, RateKeys.For(Request(snapshot, "203.0.113.9", 8)).PlanMultiplierPercent);
        var (changed, _) = Snapshot(150);
        Assert.Equal(150, RateKeys.For(Request(changed, "203.0.113.9", 8)).PlanMultiplierPercent);
    }

    [Fact]
    public void An_assignment_applies_only_between_its_start_and_end()
    {
        var (snapshot, time) = Snapshot(100, (1, 200, T0.AddHours(1), null), (2, 300, T0.AddDays(-1), T0.AddMinutes(30)));

        Assert.Equal(100, snapshot.PercentFor(1)); // not started yet
        Assert.Equal(300, snapshot.PercentFor(2));
        time.Advance(TimeSpan.FromMinutes(31));
        snapshot.Seed(100, (1, 200, T0.AddHours(1), null), (2, 300, T0.AddDays(-1), T0.AddMinutes(30)));
        Assert.Equal(100, snapshot.PercentFor(2)); // ended: back to the default
        time.Advance(TimeSpan.FromHours(1));
        snapshot.Seed(100, (1, 200, T0.AddHours(1), null));
        Assert.Equal(200, snapshot.PercentFor(1));
    }

    [Fact]
    public void Without_a_snapshot_the_multiplier_is_neutral()
    {
        Assert.Equal(100, RateKeys.For(Request(null, "203.0.113.9", 7)).PlanMultiplierPercent);
    }

    [Fact]
    public void A_header_the_visitor_sends_does_not_change_the_address()
    {
        var (snapshot, _) = Snapshot(100);
        var http = Request(snapshot, "203.0.113.9");
        http.Request.Headers["X-Forwarded-For"] = "198.51.100.77";

        Assert.Equal("203.0.113.9", RateKeys.For(http).Address);
    }

    [Fact]
    public void The_owner_is_exempt_and_other_users_are_not()
    {
        var (snapshot, _) = Snapshot(100);

        Assert.True(RateKeys.IsExempt(Request(snapshot, "203.0.113.9", 1, "owner")));
        Assert.False(RateKeys.IsExempt(Request(snapshot, "203.0.113.9", 1)));
        Assert.False(RateKeys.IsExempt(Request(snapshot, "203.0.113.9")));
    }
}
