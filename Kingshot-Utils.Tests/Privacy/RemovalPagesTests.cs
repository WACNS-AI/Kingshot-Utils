using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Search;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Privacy.PlayerRemovalsTests;

namespace Kingshot_Utils.Tests.Privacy;

public class RemovalPagesTests
{
    private const string Kungfu = "134423818"; // a member of alliance_full.json

    private static SiteFactory FactoryWith(FakeMightPulseClient fake) =>
        new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IMightPulseClient>(fake));

    private static PlayerRemovals Removals(SiteFactory f) => f.Services.GetRequiredService<PlayerRemovals>();

    private static async Task RemoveAsync(SiteFactory f, string governorId)
    {
        var id = (await Removals(f).RequestAsync(governorId, null, "please", null, CancellationToken.None)).RequestId;
        Assert.True(await Removals(f).AcceptAsync(id, null, CancellationToken.None));
    }

    private static Dictionary<string, string> Form(string governorId, string reason) =>
        new()
        {
            ["governorId"] = governorId,
            ["reason"] = reason,
            ["contact"] = "me@example.com",
        };

    [Fact]
    public async Task Request_form_files_a_pending_request()
    {
        using var f = new SiteFactory();
        var s = new UserSession(f);

        var res = await s.PostFormAsync("/privacy/remove-player", "/privacy/remove-player", Form(Gid, "This is my account."));

        // The answer is the page itself (not a redirect), so the private link never travels in a Location header; it is never cached.
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Null(res.Headers.Location);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        var sent = await res.Content.ReadAsStringAsync();
        Assert.Contains("Your request was sent. The site owner will review it.", sent);
        Assert.Contains("data-removal-receipt", sent);
        var pending = Assert.Single(await Removals(f).PendingAsync(CancellationToken.None));
        Assert.Equal(Gid, pending.GovernorId);
        Assert.Equal("me@example.com", pending.Contact);

        // The data-deletion page points tracked players here.
        var deleteData = await (await s.GetAsync("/privacy/delete-data")).Content.ReadAsStringAsync();
        Assert.Contains("href=\"/privacy/remove-player\"", deleteData);
    }

    [Fact]
    public async Task Request_form_rejects_invalid_id_and_long_reason()
    {
        using var f = new SiteFactory();
        var s = new UserSession(f);

        var badId = await s.PostFormAsync("/privacy/remove-player", "/privacy/remove-player", Form("12ab", "mine"));
        Assert.Equal(HttpStatusCode.BadRequest, badId.StatusCode);
        var badIdHtml = await badId.Content.ReadAsStringAsync();
        Assert.Contains("aria-invalid=\"true\"", System.Text.RegularExpressions.Regex.Match(badIdHtml, "<input[^>]*name=\"governorId\"[^>]*>").Value);
        Assert.Contains("data-validation=\"GovernorId\"", badIdHtml);
        Assert.Contains("k-field-error", badIdHtml);

        var longReason = await s.PostFormAsync("/privacy/remove-player", "/privacy/remove-player", Form(Gid, new string('x', 501)));
        Assert.Equal(HttpStatusCode.BadRequest, longReason.StatusCode);
        var longReasonHtml = await longReason.Content.ReadAsStringAsync();
        Assert.Contains("aria-invalid=\"true\"", System.Text.RegularExpressions.Regex.Match(longReasonHtml, "<textarea[^>]*name=\"reason\"[^>]*>").Value);
        Assert.Contains("data-validation=\"Reason\"", longReasonHtml);
        Assert.Contains("k-field-error", longReasonHtml);

        Assert.Empty(await Removals(f).PendingAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Admin_removals_requires_owner()
    {
        using var f = new SiteFactory();
        var anonymous = f.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var res = await anonymous.GetAsync("/admin/removals");

        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.StartsWith("/signin", new Uri(new Uri("http://localhost"), res.Headers.Location!).AbsolutePath);
    }

    [Fact]
    public async Task Owner_accepts_and_profile_shows_notice()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);
        var id = (await Removals(f).RequestAsync(Gid, "me@example.com", "remove me please", null, CancellationToken.None)).RequestId;
        var owner = await AdminSession.SignedInAsync(f);

        var page = await (await owner.GetAsync("/admin/removals")).Content.ReadAsStringAsync();
        Assert.Contains($"data-removal-request=\"{id}\"", page);
        Assert.Contains("remove me please", page);
        Assert.Contains("href=\"/admin/removals\"", page); // in the admin nav

        var accept = await owner.PostFormAsync("/admin/removals", $"/admin/removals/{id}/accept", new());
        Assert.Equal("/admin/removals?done=accepted", accept.Headers.Location!.OriginalString);

        var after = await (await owner.GetAsync("/admin/removals")).Content.ReadAsStringAsync();
        Assert.Contains($"data-removed=\"{Gid}\"", after);
        Assert.DoesNotContain("data-removal-request=", after);

        var profile = await f.CreateClient().GetAsync("/players/" + Gid);
        Assert.Equal(HttpStatusCode.Gone, profile.StatusCode);
        Assert.Contains("Removed at the player&#x27;s request", await profile.Content.ReadAsStringAsync());
        Assert.Equal(0, fake.TotalCalls); // no lookup for a removed player

        // Undo lets the site look them up again.
        var undo = await owner.PostFormAsync("/admin/removals", "/admin/removals/undo", new() { ["governorId"] = Gid });
        Assert.Equal("/admin/removals?done=undone", undo.Headers.Location!.OriginalString);
        Assert.False(await Removals(f).IsRemovedAsync(Gid, null, CancellationToken.None));
    }

    [Fact]
    public async Task Owner_rejects_a_request()
    {
        using var f = new SiteFactory();
        var id = (await Removals(f).RequestAsync(Gid, null, "no", null, CancellationToken.None)).RequestId;
        var owner = await AdminSession.SignedInAsync(f);

        var reject = await owner.PostFormAsync("/admin/removals", $"/admin/removals/{id}/reject", new());

        Assert.Equal("/admin/removals?done=rejected", reject.Headers.Location!.OriginalString);
        Assert.Empty(await Removals(f).PendingAsync(CancellationToken.None));
        Assert.Empty(await Removals(f).RemovedAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Profile_by_uid_of_removed_player_shows_notice()
    {
        var fake = new FakeMightPulseClient();
        using var f = FactoryWith(fake);
        await f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(Copy("player:governor:" + Gid, PlayerJson()));
        await RemoveAsync(f, Gid);

        var res = await f.CreateClient().GetAsync("/players/" + Uid);

        Assert.Equal(HttpStatusCode.Gone, res.StatusCode);
        var removedHtml = await res.Content.ReadAsStringAsync();
        Assert.Contains("data-player-removed", removedHtml);
        Assert.Contains("class=\"k-topbar\"", removedHtml);
        Assert.Equal(0, fake.TotalCalls);
    }

    [Fact]
    public async Task Saving_a_removed_players_copy_is_skipped()
    {
        using var f = new SiteFactory();
        await RemoveAsync(f, Gid);
        var store = f.Services.GetRequiredService<StoredResourceStore>();

        await store.SaveAsync(Copy("player:governor:" + Gid, PlayerJson()));

        Assert.Null(await store.GetAsync("player:governor:" + Gid));
        Assert.Empty(await f.Services.GetRequiredService<SearchIndex>().SearchPlayersAsync("Hidden Hero", 25));
    }

    [Fact]
    public async Task Indexing_skips_removed_player_inside_roster()
    {
        using var f = new SiteFactory();
        await RemoveAsync(f, Kungfu);
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "alliance_full.json"));

        await f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(Copy("alliance:1241:NAM", json));

        var search = f.Services.GetRequiredService<SearchIndex>();
        Assert.Empty(await search.SearchPlayersAsync("ungfu", 25));
        Assert.NotEmpty(await search.SearchPlayersAsync("Scorpio", 25)); // the rest of the roster is indexed
    }

    [Fact]
    public async Task Roster_shows_removed_player_without_name_or_link()
    {
        var fake = new FakeMightPulseClient();
        fake.Alliance.Returns(TestFixtures.Load<AllianceDto>("alliance_full.json"));
        using var f = FactoryWith(fake);
        await RemoveAsync(f, Kungfu);

        var html = await (await f.CreateClient().GetAsync("/alliances/1241/NAM")).Content.ReadAsStringAsync();

        Assert.Contains("data-removed-player", html);
        Assert.Contains("Removed player", html);
        Assert.DoesNotContain($"href=\"/players/{Kungfu}\"", html);
        Assert.DoesNotContain("KungfuQwerty", html);
        Assert.Contains("href=\"/players/182042648\"", html); // other members keep their link
    }

    [Fact]
    public async Task Stored_board_shows_removed_player_without_name_or_link_and_keeps_the_rank()
    {
        var fake = new FakeMightPulseClient();
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddSingleton<IMightPulseClientFactory>(new FakeMightPulseClientFactory(fake))
        );
        // The board copy was saved before the removal, so it still names the player.
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "ranks_personal_power.json"));
        await f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(Copy("ranks:1241:personal_power", json));
        await RemoveAsync(f, Kungfu);

        var res = await f.CreateClient().GetAsync("/kingdoms/1241/boards/personal_power");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(0, fake.TotalCalls); // served from the stored copy
        Assert.Contains("data-removed-player", html);
        Assert.Contains("Removed player", html);
        Assert.DoesNotContain($"href=\"/players/{Kungfu}\"", html);
        Assert.DoesNotContain("KungfuQwerty", html);
        Assert.Contains("href=\"/players/183828662\"", html); // rank 1 keeps its link
        Assert.Contains("href=\"/players/145329158\"", html); // rank 3 keeps its link
        // The removed player's row stays at rank 2, so the positions below it do not move.
        // Scoped to one row (no closing tr in between): the rank #2 and the removed marker share the row.
        Assert.Matches(new Regex("""<tr role="row" data-board-row>(?:(?!</tr>)[\s\S])*?#?2(?:(?!</tr>)[\s\S])*?data-removed-player"""), html);
    }

    [Fact]
    public async Task Compare_leaves_out_removed_players()
    {
        var fake = new FakeMightPulseClient();
        fake.PlayersBatch.Returns(TestFixtures.Load<PlayersBatchDto>("players_batch.json"));
        using var f = FactoryWith(fake);
        await RemoveAsync(f, Kungfu);

        await f.CreateClient().GetAsync($"/players/compare?ids={Kungfu},182042648");

        Assert.Equal(["182042648"], fake.LastBatchRequest!.Value.Ids);
    }
}
