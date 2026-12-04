using System.Reflection;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.Accounts.Controllers;
using Kingshot_Utils.Features.AdminData;
using Kingshot_Utils.Features.AdminData.Controllers;
using Kingshot_Utils.Features.AdminSite.Controllers;
using Kingshot_Utils.Features.Advisor.Controllers;
using Kingshot_Utils.Features.GiftCodes.Controllers;
using Kingshot_Utils.Features.Home.Controllers;
using Kingshot_Utils.Features.Refresh.Controllers;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Diagnostics;

/// <summary>Which requests are deliberately given a different deadline than their path would give them.</summary>
public class RequestDeadlineKindTests
{
    [Theory]
    [InlineData(typeof(GiftCodesController), nameof(GiftCodesController.RedeemNow))]
    [InlineData(typeof(AdminController), nameof(AdminController.Backup))]
    [InlineData(typeof(AdvisorController), nameof(AdvisorController.Save))]
    [InlineData(typeof(AccountController), nameof(AccountController.FileClaim))]
    [InlineData(typeof(AdminDataController), nameof(AdminDataController.Refresh))]
    [InlineData(typeof(AdminDataController), nameof(AdminDataController.RefreshHome))]
    [InlineData(typeof(AdminKeysController), nameof(AdminKeysController.Add))]
    [InlineData(typeof(AdminKeysController), nameof(AdminKeysController.Check))]
    public void Slow_actions_have_the_long_deadline(Type controller, string action)
    {
        var attribute = controller.GetMethod(action)!.GetCustomAttribute<RequestDeadlineAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(DeadlineKind.Long, attribute.Kind);
    }

    [Fact]
    public void The_visitor_refresh_is_no_longer_a_long_request()
    {
        // It hands the refresh to the visitor lane and waits only within the page's budget, so it keeps the ordinary public deadline.
        Assert.Null(typeof(RefreshController).GetMethod(nameof(RefreshController.Refresh))!.GetCustomAttribute<RequestDeadlineAttribute>());
    }

    [Fact]
    public void The_home_claim_is_fast_and_has_the_ordinary_deadline()
    {
        // It starts a background run and answers at once, so it must not be given the long deadline.
        var attribute = typeof(HomeController).GetMethod(nameof(HomeController.Claim))!.GetCustomAttribute<RequestDeadlineAttribute>();

        Assert.True(attribute is null || attribute.Kind == DeadlineKind.Public);
    }

    [Fact]
    public void The_factory_reset_has_no_deadline()
    {
        var attribute = typeof(AdminResetController).GetMethod(nameof(AdminResetController.Factory))!.GetCustomAttribute<RequestDeadlineAttribute>();

        Assert.NotNull(attribute);
        Assert.Equal(DeadlineKind.None, attribute.Kind);
    }

    [Fact]
    public void Static_asset_endpoints_have_no_deadline()
    {
        using var f = new SiteFactory();

        var assets = f
            .Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.RoutePattern.RawText is { } text && text.StartsWith("css/site.css", StringComparison.Ordinal))
            .ToList();

        Assert.NotEmpty(assets);
        Assert.All(assets, e => Assert.Equal(DeadlineKind.None, e.Metadata.GetMetadata<RequestDeadlineAttribute>()?.Kind));
    }
}
