using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Data;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.Privacy.PlayerRemovalsTests;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>The private status page of a removal request (S8-e): what it shows in each state, that a wrong link looks like no link, and the sweep that follows.</summary>
public sealed class RemovalReceiptPagesTests
{
    private static PlayerRemovals Removals(SiteFactory f) => f.Services.GetRequiredService<PlayerRemovals>();

    private static async Task<string> Body(HttpResponseMessage r) => await r.Content.ReadAsStringAsync();

    // Only what differs per render: the antiforgery token, and the clock (the header strip's countdown carries the current time).
    private static string SameRender(string html) =>
        System.Text.RegularExpressions.Regex.Replace(
            System.Text.RegularExpressions.Regex.Replace(html, @"(name=""__RequestVerificationToken""[^>]*?value="")[^""]*", "$1"),
            @"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?Z|(?<=data-k-cd-val=""\w+"">)\d+",
            "T"
        );

    private static async Task<(long Id, string Token)> FileAsync(SiteFactory f)
    {
        var receipt = await Removals(f).RequestAsync(Gid, "me@example.com", "This is my account.", "203.0.113.9", CancellationToken.None);
        return (receipt.RequestId, receipt.Token);
    }

    [Fact]
    public async Task A_pending_request_shows_the_date_and_the_promised_days_and_is_private()
    {
        using var f = new SiteFactory();
        var (_, token) = await FileAsync(f);

        var res = await f.CreateClient().GetAsync("/privacy/removal/" + token);
        var html = await Body(res);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("data-removal-status=\"pending\"", html);
        Assert.Contains("Received on", html);
        Assert.Contains("within 7 days", html);
        Assert.Contains("no-store", res.Headers.CacheControl!.ToString());
        Assert.Contains("noindex", string.Join(",", res.Headers.GetValues("X-Robots-Tag")));
        Assert.Equal("no-referrer", res.Headers.GetValues("Referrer-Policy").Single());
        Assert.DoesNotContain("me@example.com", html); // no contact, no name
        Assert.DoesNotContain(Gid, html);
    }

    [Fact]
    public async Task An_unknown_and_a_malformed_link_get_the_same_404()
    {
        using var f = new SiteFactory();
        var client = f.CreateClient();
        var unknown = await client.GetAsync("/privacy/removal/" + new string('a', 43));
        var malformed = await client.GetAsync("/privacy/removal/not-a-token");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        Assert.Contains("data-removal-notfound", await Body(unknown));
        // The same page: only the per-render antiforgery token of the layout's language form may differ.
        Assert.Equal(SameRender(await Body(unknown)), SameRender(await Body(malformed)));
        Assert.DoesNotContain("not-a-token", await Body(malformed));
        Assert.Contains("no-store", unknown.Headers.CacheControl!.ToString());
    }

    [Fact]
    public async Task Accepting_with_a_note_shows_done_the_note_and_what_was_deleted()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(Copy("player:governor:" + Gid, PlayerJson()));
        var (id, token) = await FileAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var accept = await owner.PostFormAsync("/admin/removals", $"/admin/removals/{id}/accept", new() { ["note"] = "Removed, thank you." });
        Assert.Equal("/admin/removals?done=accepted", accept.Headers.Location!.OriginalString);

        var html = await Body(await f.CreateClient().GetAsync("/privacy/removal/" + token));
        Assert.Contains("data-removal-status=\"accepted\"", html);
        Assert.Contains("Removed, thank you.", html);
        Assert.Contains("data-cleared=\"stored_resources\"", html);
        var json = await db.ExecuteScalarAsync<string>("SELECT CAST(cleared_json AS CHAR) FROM player_removal_requests WHERE id = @id", new { id });
        Assert.Contains("\"stored_resources\"", json);
        Assert.DoesNotContain("Hidden Hero", json!); // counts only, never a name
    }

    [Fact]
    public async Task Rejecting_with_a_note_shows_not_accepted_and_the_note()
    {
        using var f = new SiteFactory();
        var (id, token) = await FileAsync(f);
        var owner = await AdminSession.SignedInAsync(f);

        var reject = await owner.PostFormAsync("/admin/removals", $"/admin/removals/{id}/reject", new() { ["note"] = "We could not match the ID." });
        Assert.Equal("/admin/removals?done=rejected", reject.Headers.Location!.OriginalString);

        var html = await Body(await f.CreateClient().GetAsync("/privacy/removal/" + token));
        Assert.Contains("data-removal-status=\"rejected\"", html);
        Assert.Contains("We could not match the ID.", html);
        Assert.DoesNotContain("data-removal-cleared", html);
    }

    [Fact]
    public async Task The_admin_list_shows_decided_requests_with_their_counts()
    {
        using var f = new SiteFactory();
        await f.Services.GetRequiredService<StoredResourceStore>().SaveAsync(Copy("player:governor:" + Gid, PlayerJson()));
        var (id, _) = await FileAsync(f);
        var owner = await AdminSession.SignedInAsync(f);
        await owner.PostFormAsync("/admin/removals", $"/admin/removals/{id}/accept", new() { ["note"] = "Done." });

        var page = await Body(await owner.GetAsync("/admin/removals"));

        Assert.Contains($"data-decided=\"{id}\"", page);
        Assert.Contains("stored_resources 1", page);
        Assert.Contains("Done.", page);
    }

    [Fact]
    public async Task The_sweep_clears_contact_then_deletes_the_request_and_keeps_the_removal_list_entry()
    {
        using var f = new SiteFactory();
        var removals = Removals(f);
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var (id, token) = await FileAsync(f);
        Assert.True(await removals.AcceptAsync(id, null, CancellationToken.None));
        await db.ExecuteAsync("UPDATE player_removal_requests SET decided_utc = @old WHERE id = @id", new { old = DateTime.UtcNow.AddDays(-100), id });

        Assert.Equal(1, await removals.ScrubContactsAsync(DateTime.UtcNow.AddDays(-90)));
        var row = await db.QueryAsync<ContactRow>("SELECT contact AS Contact, ip AS Ip FROM player_removal_requests WHERE id = @id", new { id });
        Assert.Null(row.Single().Contact);
        Assert.Null(row.Single().Ip);
        Assert.NotNull(await removals.StatusByTokenAsync(token)); // the status page still answers

        Assert.Equal(1, await removals.DeleteDecidedAsync(DateTime.UtcNow.AddDays(-50)));
        Assert.Null(await removals.StatusByTokenAsync(token));
        Assert.True(await removals.IsRemovedAsync(Gid, null, CancellationToken.None));
    }

    [Fact]
    public async Task A_pending_request_is_never_scrubbed_or_deleted()
    {
        using var f = new SiteFactory();
        var removals = Removals(f);
        var (_, token) = await FileAsync(f);

        Assert.Equal(0, await removals.ScrubContactsAsync(DateTime.UtcNow.AddYears(1)));
        Assert.Equal(0, await removals.DeleteDecidedAsync(DateTime.UtcNow.AddYears(1)));
        Assert.NotNull(await removals.StatusByTokenAsync(token));
    }

    private sealed class ContactRow
    {
        public string? Contact { get; set; }
        public string? Ip { get; set; }
    }

    [Fact]
    public async Task The_form_answer_shows_the_private_link_once_and_the_page_it_names_works()
    {
        using var f = new SiteFactory();
        var s = new UserSession(f);

        var res = await s.PostFormAsync("/privacy/remove-player", "/privacy/remove-player", new() { ["governorId"] = Gid, ["reason"] = "This is my account.", ["contact"] = "" });
        var html = await Body(res);
        var link = Regex.Match(html, "value=\"https?://[^/\"]+(/privacy/removal/[A-Za-z0-9_-]{43})\"");

        Assert.True(link.Success);
        Assert.Contains("data-removal-link-copy", html);
        Assert.Equal(HttpStatusCode.OK, (await s.GetAsync(link.Groups[1].Value)).StatusCode);
        // Reloading the old redirect target shows no link: it is only ever in that one response.
        Assert.DoesNotContain("data-removal-receipt", await Body(await s.GetAsync("/privacy/remove-player?sent=1")));
    }
}
