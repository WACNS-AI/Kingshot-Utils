using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Access;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Events;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.BearHunt;

public class BearHuntPagesTests
{
    private const string Gid = "123456789";

    private static BearHuntStore Store(EventsEnv env) => env.Get<BearHuntStore>();

    private static long IdFrom(HttpResponseMessage res) =>
        long.Parse(
            Regex.Match(res.Headers.Location!.OriginalString, @"/admin/bear-hunt/(\d+)").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture
        );

    [Fact]
    public async Task Owner_creates_hunt_from_event_signups()
    {
        using var env = new EventsEnv();
        env.KnowPlayer(Gid, name: "Ann");
        var type = await env.TypeAsync("bear-hunt");
        var ev = await env.EventAsync("bear-hunt", inHours: 24);
        await env.Signups.AddByOwnerAsync(ev, type, new SignupInput(Gid, null, null, null, null, null));
        var owner = await AdminSession.SignedInAsync(env.Site);

        var page = await (await owner.GetAsync("/admin/bear-hunt")).Content.ReadAsStringAsync();
        Assert.Contains($"data-hunt-event=\"{ev.Id}\"", page);

        var create = await owner.PostFormAsync(
            "/admin/bear-hunt",
            "/admin/bear-hunt",
            new() { ["source"] = "event", ["eventId"] = ev.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) }
        );
        Assert.Equal(HttpStatusCode.Redirect, create.StatusCode);
        Assert.EndsWith("?done=created", create.Headers.Location!.OriginalString);
        var hunt = (await Store(env).GetAsync(IdFrom(create)))!;
        Assert.Equal(ev.StartsUtc, hunt.HuntUtc);
        Assert.Equal(ev.Id, hunt.EventId);
        var entry = Assert.Single(await Store(env).EntriesAsync(hunt.Id));
        Assert.Equal((Gid, "Ann", true, (bool?)null), (entry.GovernorId, entry.Name, entry.Expected, entry.Joined));

        var html = await (await owner.GetAsync($"/admin/bear-hunt/{hunt.Id}")).Content.ReadAsStringAsync();
        Assert.Contains($"data-hunt-entry=\"{Gid}\"", html);
        Assert.Contains("data-hunt-from-event", html);
        Assert.DoesNotContain("type=\"file\"", html); // no screenshot upload until file storage exists
    }

    [Fact]
    public async Task Copy_previous_resets_attendance_and_damage()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var first = await store.CreateAsync(env.Now.AddDays(-2), null, null, null);
        await store.AddAsync(first.Id, "Ann", null, s);
        var line = Assert.Single(await store.EntriesAsync(first.Id));
        await store.SaveEntriesAsync(first, [new EntryEdit(line.Id, true, true, 5_000_000, 1, 2)]);
        var owner = await AdminSession.SignedInAsync(env.Site);

        var create = await owner.PostFormAsync(
            "/admin/bear-hunt",
            "/admin/bear-hunt",
            new()
            {
                ["source"] = "previous",
                ["huntUtc"] = env.Now.ToString("yyyy-MM-dd'T'HH:mm", System.Globalization.CultureInfo.InvariantCulture),
            }
        );
        Assert.EndsWith("?done=copied", create.Headers.Location!.OriginalString);
        var copy = Assert.Single(await store.EntriesAsync(IdFrom(create)));
        Assert.Equal(
            ("name:ann", true, (bool?)null, (long?)null, (int?)null, (int?)2),
            (copy.PlayerKey, copy.Expected, copy.Joined, copy.Damage, copy.Rank, copy.Row)
        );

        var bad = await owner.PostFormAsync("/admin/bear-hunt", "/admin/bear-hunt", new() { ["source"] = "empty", ["huntUtc"] = "soon" });
        Assert.Equal("/admin/bear-hunt?error=time", bad.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task Accepting_removal_deletes_padded_and_canonical_bear_hunt_entries()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        var settings = await env.Get<ISiteSettingsService>().GetAsync();
        await store.AddAsync(hunt.Id, "Padded", "0012345", settings);
        await store.AddAsync(hunt.Id, "Canonical", "12345", settings);
        await store.AddAsync(hunt.Id, "Unrelated", "12346", settings);
        Assert.Equal(3, (await store.EntriesAsync(hunt.Id)).Count);

        var removals = env.Get<PlayerRemovals>();
        var request = (await removals.RequestAsync("0012345", null, "please", null)).RequestId;
        Assert.True(await removals.AcceptAsync(request, null));

        Assert.Equal("12346", Assert.Single(await store.EntriesAsync(hunt.Id)).GovernorId);
    }

    [Fact]
    public async Task Import_does_not_attach_a_removed_identity_to_an_existing_name()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        var settings = await env.Get<ISiteSettingsService>().GetAsync();
        await store.AddAsync(hunt.Id, "Ann", null, settings);
        var removals = env.Get<PlayerRemovals>();
        Assert.True(await removals.AcceptAsync((await removals.RequestAsync(Gid, null, "please", null)).RequestId, null));

        var changes = await store.ApplyImportAsync(hunt, [new ImportRow(1, "Ann", Gid, 5_000, null, null, true, false)], settings);

        Assert.Equal((0, 0), changes);
        var entry = Assert.Single(await store.EntriesAsync(hunt.Id));
        Assert.Null(entry.GovernorId);
        Assert.Null(entry.Damage);
    }

    [Fact]
    public async Task Owner_pastes_results_previews_and_saves()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        await store.AddAsync(hunt.Id, "Ann", null, await env.Get<ISiteSettingsService>().GetAsync());
        var owner = await AdminSession.SignedInAsync(env.Site);
        var importUrl = $"/admin/bear-hunt/{hunt.Id}/import";

        var preview = await owner.PostFormAsync(
            importUrl,
            importUrl,
            new() { ["text"] = "Name\tDamage\tRow\nann\t1.5B\t2\nBo\t300M\t\nCy\tlots\t" }
        );
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var html = await preview.Content.ReadAsStringAsync();
        Assert.Contains("data-import-preview", html);
        Assert.Contains("data-map=\"Damage\" data-chosen=\"1\"", html);
        Assert.Contains("data-import-row=\"4\" data-invalid=\"true\"", html);
        var data = WebUtility.HtmlDecode(
            Regex.Match(html, "<textarea name=\"data\"[^>]*>(.*?)</textarea>", RegexOptions.Singleline).Groups[1].Value
        );
        Assert.Contains("1.5B", data);

        var save = await owner.PostFormAsync(
            importUrl,
            importUrl + "/save",
            new()
            {
                ["data"] = data,
                ["Name"] = "0",
                ["Damage"] = "1",
                ["Row"] = "2",
                ["HeaderRow"] = "true",
            }
        );
        Assert.EndsWith("?done=imported#results", save.Headers.Location!.OriginalString);
        var entries = await store.EntriesAsync(hunt.Id);
        Assert.Equal(2, entries.Count); // "ann" matched Ann; Cy's damage did not parse and was skipped
        var ann = entries.Single(e => e.PlayerKey == "name:ann");
        Assert.Equal(((long?)1_500_000_000, (bool?)true, (int?)2, true), (ann.Damage, ann.Joined, ann.Row, ann.Expected));
        var bo = entries.Single(e => e.PlayerKey == "name:bo");
        Assert.Equal(((long?)300_000_000, (bool?)true, false), (bo.Damage, bo.Joined, bo.Expected));

        var empty = await owner.PostFormAsync(importUrl, importUrl, new() { ["text"] = "" });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Contains("data-import-error=\"Empty\"", await empty.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Owner_edits_entries_in_one_form()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        await store.AddAsync(hunt.Id, "Ann", null, s);
        await store.AddAsync(hunt.Id, "Bo", null, s);
        var lines = await store.EntriesAsync(hunt.Id);
        var ann = lines.Single(e => e.Name == "Ann");
        var bo = lines.Single(e => e.Name == "Bo");
        var owner = await AdminSession.SignedInAsync(env.Site);
        var url = $"/admin/bear-hunt/{hunt.Id}";

        var bad = await owner.PostFormAsync(
            url,
            url + "/entries",
            new() { ["e[0].Id"] = ann.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), ["e[0].Damage"] = "many" }
        );
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("data-bad-lines", await bad.Content.ReadAsStringAsync());

        var save = await owner.PostFormAsync(
            url,
            url + "/entries",
            new()
            {
                ["e[0].Id"] = ann.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["e[0].Expected"] = "true",
                ["e[0].Joined"] = "yes",
                ["e[0].Damage"] = "2.5M",
                ["e[0].Rank"] = "1",
                ["e[0].Row"] = "1",
                ["e[1].Id"] = bo.Id.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["e[1].Expected"] = "true",
                ["e[1].Joined"] = "no",
            }
        );
        Assert.EndsWith("?done=updated#results", save.Headers.Location!.OriginalString);
        var after = await store.EntriesAsync(hunt.Id);
        Assert.Equal(
            ((long?)2_500_000, (bool?)true, (int?)1),
            (after.Single(e => e.Id == ann.Id).Damage, after.Single(e => e.Id == ann.Id).Joined, after.Single(e => e.Id == ann.Id).Rank)
        );
        Assert.Equal(((long?)null, (bool?)false), (after.Single(e => e.Id == bo.Id).Damage, after.Single(e => e.Id == bo.Id).Joined));
    }

    [Fact]
    public async Task Owner_saves_settings_and_bad_values_are_refused()
    {
        using var env = new EventsEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var fields = new Dictionary<string, string>
        {
            ["BearHuntRecentHunts"] = "5",
            ["BearHuntTopCount"] = "3",
            ["BearHuntMinHunts"] = "2",
            ["BearHuntFrontRows"] = "2",
            ["BearHuntUnreliableBelowPercent"] = "60",
            ["BearHuntPromotionAttendancePercent"] = "80",
            ["BearHuntPromotionGrowthPercent"] = "5",
            ["BearHuntImportMaxRows"] = "100",
            ["BearHuntImportMaxKb"] = "64",
            ["BearHuntIntro"] = "Hunts at 20:00 UTC",
        };
        var save = await owner.PostFormAsync("/admin/bear-hunt", "/admin/bear-hunt/settings", fields);
        Assert.Equal("/admin/bear-hunt?done=saved", save.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            (5, 2, 60, 64, "Hunts at 20:00 UTC"),
            (s.BearHuntRecentHunts, s.BearHuntFrontRows, s.BearHuntUnreliableBelowPercent, s.BearHuntImportMaxKb, s.BearHuntIntro)
        );

        fields["BearHuntFrontRows"] = "0";
        var bad = await owner.PostFormAsync("/admin/bear-hunt", "/admin/bear-hunt/settings", fields);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Contains("BearHuntFrontRows", await bad.Content.ReadAsStringAsync());
        Assert.Equal(2, (await env.Get<ISiteSettingsService>().GetAsync()).BearHuntFrontRows);
    }

    [Fact]
    public async Task Admin_pages_are_owner_only()
    {
        using var env = new EventsEnv();
        var hunt = await Store(env).CreateAsync(env.Now, null, null, null);
        var s = new UserSession(env.Site);
        Assert.NotEqual(HttpStatusCode.OK, (await s.GetAsync("/admin/bear-hunt")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await s.GetAsync($"/admin/bear-hunt/{hunt.Id}")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await s.GetAsync($"/admin/bear-hunt/{hunt.Id}/import")).StatusCode);
    }

    [Fact]
    public async Task Public_page_shows_report_sections_and_dash_for_missing()
    {
        using var env = new EventsEnv();
        var store = Store(env);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        var visitor = new UserSession(env.Site);

        var empty = await (await visitor.GetAsync("/bear-hunt")).Content.ReadAsStringAsync();
        Assert.Contains("data-bearhunt-empty", empty);

        var hunt = await store.CreateAsync(env.Now, 1, "Good run", null);
        await store.AddAsync(hunt.Id, "Ann", Gid, s);
        await store.AddAsync(hunt.Id, "Bo", null, s);
        var ann = (await store.EntriesAsync(hunt.Id)).Single(e => e.Name == "Ann");
        await store.SaveEntriesAsync(hunt, [new EntryEdit(ann.Id, true, true, 7_000_000, 1, 1)]);

        var html = await (await visitor.GetAsync("/bear-hunt")).Content.ReadAsStringAsync();
        Assert.Contains("data-bearhunt-trend", html);
        Assert.Contains($"data-top=\"{Gid}\"", html);
        Assert.Contains("data-bearhunt-unreliable", html);
        Assert.Contains("data-bearhunt-promotion", html);
        Assert.Contains("data-attendance=\"name:bo\"", html);
        Assert.DoesNotContain("data-bearhunt-manage", html);

        var detail = await (await visitor.GetAsync($"/bear-hunt/{hunt.Id}")).Content.ReadAsStringAsync();
        Assert.Contains("Good run", detail);
        var boRow = Regex.Match(detail, "<tr [^>]*data-hunt-entry=\"name:bo\"[^>]*>(.*?)</tr>", RegexOptions.Singleline).Groups[1].Value;
        Assert.Contains("—", boRow);
        Assert.DoesNotContain(">0<", boRow);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/bear-hunt/999999")).StatusCode);
    }

    [Fact]
    public async Task Hidden_feature_is_404_and_leaves_the_nav()
    {
        using var env = new EventsEnv();
        await env.Get<FeatureAccessStore>().SaveAsync(BearHuntFeatures.View, Audiences.Off);
        var visitor = new UserSession(env.Site);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/bear-hunt")).StatusCode);
        Assert.DoesNotContain("data-nav=\"bear-hunt\"", await (await visitor.GetAsync("/")).Content.ReadAsStringAsync());
    }
}
