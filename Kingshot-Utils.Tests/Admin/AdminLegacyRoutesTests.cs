using Kingshot_Utils.Admin;

namespace Kingshot_Utils.Tests.Admin;

public class AdminLegacyRoutesTests
{
    [Theory]
    [InlineData("settings", null, null, "/admin/settings")]
    [InlineData("Controls", "cache", "Ok", "/admin/controls?done=cache&conn=Ok")]
    [InlineData("controls", null, "Ok", "/admin/controls?conn=Ok")]
    [InlineData("status", null, null, "/admin/status")]
    [InlineData("password", "password", null, "/admin/password?done=password")]
    [InlineData("settings", "evil\"><x>", null, "/admin/settings")]
    [InlineData("settings", null, "nope", "/admin/settings")]
    [InlineData("bogus", "saved", null, null)]
    [InlineData(null, "saved", null, null)]
    public void Old_tab_urls_map_to_their_new_pages(string? tab, string? done, string? conn, string? expected) =>
        Assert.Equal(expected, AdminLegacyRoutes.TargetFor(tab, done, conn));
}
