using System.Net;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Access;

public class SiteAccessTests
{
    [Fact]
    public async Task Anonymous_request_to_home_is_allowed_through_site_access_policy()
    {
        using var f = new SiteFactory();
        var r = await f.CreateClient().GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
    }
}
