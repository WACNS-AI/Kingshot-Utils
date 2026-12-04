using System.Net;
using System.Text.Json;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Advisor;

/// <summary>
/// Opening the Advisor uses stored data only: it never waits on a fetch and never starts one. Shown by what happened (no outside
/// call, nothing in the visitor lane), not by timing.
/// </summary>
public sealed class AdvisorNoCallOutTests
{
    private const string Id = "183828662";
    private const int Kingdom = 1241;

    private static SiteFactory NewSite(FakeMightPulseClient fake) =>
        TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(services =>
            {
                services.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
                services.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });

    private static async Task<UserSession> LinkedPlayerAsync(SiteFactory site)
    {
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-nocall"));
        using var scope = site.Services.CreateScope();
        var userId = player.UserId!.Value;
        Assert.Equal(GovernorLinkResult.Linked, await scope.ServiceProvider.GetRequiredService<GovernorLinkStore>().LinkAsync(userId, Id));
        await scope.ServiceProvider.GetRequiredService<UserHomeStore>().SetAsync(userId, Kingdom, null);
        return player;
    }

    [Fact]
    public async Task Opening_advisor_makes_no_outside_call()
    {
        var fake = new FakeMightPulseClient();
        // Anything that did reach the outside API would be held, so a page that waited on it could never answer.
        fake.PlayerGate = new TaskCompletionSource().Task;
        using var site = NewSite(fake);
        var player = await LinkedPlayerAsync(site);

        var res = await player.GetAsync("/advisor");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(0, fake.TotalCalls);
        Assert.Equal(0, site.Services.GetRequiredService<VisitorFetchLane>().PendingCount);
    }

    [Fact]
    public async Task Opening_advisor_uses_stored_data_when_present()
    {
        var fake = new FakeMightPulseClient();
        using var site = NewSite(fake);
        var player = await LinkedPlayerAsync(site);
        var profile = TestFixtures.Load<PlayerDto>("player_full.json")!;
        await site.Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(
                new StoredCopy(
                    new PlayerResource(Id, PlayerIdType.GovernorId).Key,
                    JsonSerializer.Serialize(profile, MightPulseJson.Options),
                    MightPulseStatus.Ok,
                    DateTimeOffset.UtcNow,
                    0,
                    null,
                    null
                )
            );

        var html = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();

        Assert.Contains(profile.Player!.NickName!, html);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task A_stored_only_miss_is_unavailable_queues_nothing_and_the_scope_ends_with_it()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(TestFixtures.Load<PlayerDto>("player_full.json")!);
        using var site = NewSite(fake);
        // A request is in flight, so without the scope this look-up would go through the visitor lane.
        site.Services.GetRequiredService<IHttpContextAccessor>().HttpContext = new DefaultHttpContext();
        var client = site.Services.GetRequiredService<IMightPulseClient>();
        var lane = site.Services.GetRequiredService<VisitorFetchLane>();

        MightPulseResult<PlayerDto> inside;
        using (StoredOnly.Use())
        {
            Assert.True(StoredOnly.Now);
            using (StoredOnly.Use())
                Assert.True(StoredOnly.Now);
            Assert.True(StoredOnly.Now); // the inner scope restored the outer one
            inside = await client.GetPlayerAsync(Id);
        }

        Assert.False(StoredOnly.Now);
        Assert.Equal(MightPulseStatus.Unavailable, inside.Status);
        Assert.Equal("stored_only", inside.ErrorCode);
        Assert.Equal(0, fake.TotalCalls);
        Assert.Equal(0, lane.PendingCount);

        // Outside the scope the same look-up fetches as usual: nothing was remembered about the miss.
        var after = await client.GetPlayerAsync(Id);
        Assert.Equal(MightPulseStatus.Ok, after.Status);
        Assert.Equal(1, fake.Player.Calls);
    }
}
