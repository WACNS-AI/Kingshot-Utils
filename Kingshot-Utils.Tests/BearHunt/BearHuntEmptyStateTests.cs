using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Tests.Events;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.BearHunt;

/// <summary>DC-5: the Bear Hunt empty state names the next hunt from the calendar only for a visitor who may see the calendar.</summary>
public class BearHuntEmptyStateTests
{
    private static async Task<string> PageAsync(EventsEnv env) =>
        await (await new UserSession(env.Site).GetAsync("/bear-hunt")).Content.ReadAsStringAsync();

    [Fact]
    public async Task The_empty_state_names_the_next_hunt_from_the_calendar_when_it_is_visible()
    {
        using var env = new EventsEnv();
        await env.EventAsync("bear-hunt", inHours: 48);

        var html = await PageAsync(env);

        Assert.Contains("The next hunt is", html);
        Assert.Contains("href=\"/schedule\"", html);
    }

    [Theory]
    [InlineData("off")]
    [InlineData("signed-in")]
    [InlineData("plan:supporter")]
    public async Task A_hidden_or_restricted_calendar_is_not_read_for_the_next_hunt(string access)
    {
        using var env = new EventsEnv();
        await env.EventAsync("bear-hunt", inHours: 48);
        await env.Get<FeatureAccessStore>().SaveAsync(EventFeatures.Calendar, access);

        var html = await PageAsync(env);

        Assert.Contains("No hunt is scheduled yet.", html);
        Assert.DoesNotContain("The next hunt is", html);
    }
}
