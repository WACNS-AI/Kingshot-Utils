using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Advisor;

public sealed class AdvisorPageTests
{
    [Fact]
    public async Task SavesAndRefreshesAccountWithoutLosingManualFieldsOrExposingThemToAnotherUser()
    {
        var fake = new FakeMightPulseClient();
        fake.Player.Returns(new PlayerDto
        {
            Player = new() { NickName = "Test Governor", Kid = 2585, TownCenterLevel = 25, X = 912 },
            Heroes = [new() { Name = "Test Tracked Hero" }],
        });
        var next = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds();
        fake.Events.Returns(new KingdomEventsDto
        {
            Categories = [new() { Name = "Events", Events = [new() { Name = "Upcoming Officer Project", BeginTs = next, EndTs = next + 86400 }] }],
        });

        using var site = TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .ConfigureTestServices(services =>
            {
                services.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake));
                services.AddSingleton<IApiKeyStore>(new FakeApiKeyStore().Add(1));
            });

        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-primary"));
        var other = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-other"));
        var form = new Dictionary<string, string>
        {
            ["Account.Promotion.SourceTier"] = "7",
            ["Account.Promotion.TargetTier"] = "8",
            ["Account.Promotion.Count"] = "100",
            ["Account.Promotion.DurationMinutes"] = "75",
            ["Account.Promotion.PointsPerTroop"] = "9",
            ["Account.Promotion.CurrentPoints"] = "1200",
            ["Account.Promotion.TargetPoints"] = "2000",
            ["Account.Priority"] = "EventRewards",
            ["Account.EventPlanningHours"] = "72",
            ["Account.TrainingReserveMinutes"] = "30",
            ["Account.GovernorId"] = "183828662",
            ["Account.UpgradeGoal.Target"] = "T9",
            ["Account.UpgradeGoal.TroopType"] = "Archers",
            ["Account.UpgradeGoal.Builders"] = "2",
            ["Account.Embassy"] = "24",
            ["Account.TownCenter"] = "24",
            ["Account.Range"] = "24",
            ["Account.Bread"] = "2000000",
            ["Account.BreadInChests"] = "3000000",
            ["Account.AdditionalAccountDetails"] = "Private advisor note",
        };

        for (var i = 0; i < 11; i++)
            form[$"Account.Troops[{i}].Infantry"] = i == 7 ? "21899" : "";

        var saved = await player.PostFormAsync("/advisor", "/advisor", form);
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);

        form["refreshProfile"] = "true";
        var refreshed = await player.PostFormAsync("/advisor", "/advisor", form);
        Assert.Equal(HttpStatusCode.Redirect, refreshed.StatusCode);

        // Opening the page reads stored data only, so the kingdom's events must be stored for the page to show them.
        await site.Services.GetRequiredService<StoredResourceStore>()
            .SaveAsync(
                new StoredCopy(
                    new EventsResource(2585).Key,
                    JsonSerializer.Serialize(fake.Events.Result.Value, MightPulseJson.Options),
                    MightPulseStatus.Ok,
                    DateTimeOffset.UtcNow,
                    0,
                    null,
                    null
                )
            );

        var html = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        Assert.Contains("Test Governor", html);
        Assert.Contains("Test Tracked Hero", html);
        Assert.Contains("Upcoming Officer Project", html);
        // A stat's label and its number sit in two elements; read as text they are "label number".
        var plan = AdvisorResultsPinTests.ResultText(html);
        Assert.Contains("Estimated batch points 900", plan);
        Assert.Contains("Minimum troops needed at this scoring rate 89", plan);
        Assert.Contains("Confirm the dates and scoring for Upcoming Officer Project", html);
        Assert.Contains("""<option selected="selected" value="2">Event rewards</option>""", html);
        Assert.Contains("Private advisor note", html);
        Assert.Contains("Upgrade route", html);
        Assert.Contains("Range 26", html);
        Assert.Contains("11,000,000", html);
        Assert.Matches(new Regex("name=\"Account.Troops\\[7\\]\\.Infantry\"[^>]*value=\"21899\""), html);

        var types = site.Services.GetRequiredService<EventTypeStore>();
        var type = (await types.FindBySlugAsync("swordland-showdown"))!;
        await site.Services.GetRequiredService<EventStore>().CreateAsync(type, DateTime.UtcNow.AddDays(2), null, false);
        var shown = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        Assert.Contains("Next event on the alliance calendar", shown);

        var access = site.Services.GetRequiredService<FeatureAccessStore>();
        await access.SaveAsync(EventFeatures.Calendar, Audiences.Off);
        await site.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { HomeKingdomId = 1241 });
        await access.SaveAsync(BrowseOtherGate.Feature, Audiences.Off);
        var blocked = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Next event on the alliance calendar", blocked);
        Assert.DoesNotContain("Upcoming Officer Project", blocked);

        await access.SaveAsync("player.location", Audiences.Off);
        await access.SaveAsync("player.heroes-gear", Audiences.Off);
        var restricted = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Test Tracked Hero", restricted);
        Assert.DoesNotMatch("""name="Account.MapX"[^>]*value="912" """.TrimEnd(), restricted);

        var removals = site.Services.GetRequiredService<PlayerRemovals>();
        var removal = (await removals.RequestAsync("183828662", null, "Remove the test governor", null)).RequestId;
        Assert.True(await removals.AcceptAsync(removal, null));
        var removed = await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Test Governor", removed);
        Assert.Contains("Private advisor note", removed);
        var calls = fake.Player.Calls;
        Assert.Equal(HttpStatusCode.Redirect, (await player.PostFormAsync("/advisor", "/advisor", form)).StatusCode);
        Assert.Equal(calls, fake.Player.Calls);

        var otherHtml = await (await other.GetAsync("/advisor")).Content.ReadAsStringAsync();
        Assert.DoesNotContain("Test Governor", otherHtml);
        Assert.DoesNotContain("Private advisor note", otherHtml);
    }
    [Fact]
    public async Task AdvisorReadsUseTheLiveApiRateLimit()
    {
        using var site = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        await site.Services.GetRequiredService<ISiteSettingsService>().SaveAsync(new SiteSettings { PerIpPermitsPerMinute = 1 });
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-limited"));

        Assert.Equal(HttpStatusCode.OK, (await player.GetAsync("/advisor")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await player.GetAsync("/advisor")).StatusCode);
    }
}
