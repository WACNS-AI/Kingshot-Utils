using System.Globalization;
using System.Net;
using Kingshot_Utils.Features.BearHunt;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Events;
using static Kingshot_Utils.Tests.Admin.RenderedForm;

namespace Kingshot_Utils.Tests.BearHunt;

/// <summary>
/// The owner's Bear Hunt pages post what they render: each form is read off the page, changed the way an owner would and
/// posted with every field the page offered; the saved values are read back from the stores.
/// </summary>
public class BearHuntFormsTests
{
    private static List<string> Sorted(params string[] names) => [.. names.Order(StringComparer.Ordinal)];

    private static string Id(long id) => id.ToString(CultureInfo.InvariantCulture);

    [Fact]
    public async Task The_hunt_list_forms_create_a_hunt_and_save_the_settings()
    {
        using var env = new EventsEnv();
        var owner = await AdminSession.SignedInAsync(env.Site);
        var html = await (await owner.GetAsync("/admin/bear-hunt")).Content.ReadAsStringAsync();

        var create = One(html, "/admin/bear-hunt");
        Assert.Equal(Sorted("source", "eventId", "huntUtc", "trap", "note"), create.Offered);
        var created = await create.SubmitAsync(
            owner,
            "/admin/bear-hunt",
            Changes(("source", "empty"), ("huntUtc", "2026-12-18T20:00"), ("trap", "2"), ("note", "Second trap"))
        );
        Assert.EndsWith("?done=created", created.Headers.Location!.OriginalString);
        var hunt = Assert.Single(await env.Get<BearHuntStore>().RecentAsync(5));
        Assert.Equal((new DateTime(2026, 12, 18, 20, 0, 0), 2, "Second trap"), (hunt.HuntUtc, hunt.Trap, hunt.Note));

        var settings = One(html, "/admin/bear-hunt/settings");
        Assert.Equal(
            Sorted(
                "BearHuntRecentHunts",
                "BearHuntTopCount",
                "BearHuntMinHunts",
                "BearHuntFrontRows",
                "BearHuntUnreliableBelowPercent",
                "BearHuntPromotionAttendancePercent",
                "BearHuntPromotionGrowthPercent",
                "BearHuntImportMaxRows",
                "BearHuntImportMaxKb",
                "BearHuntIntro"
            ),
            settings.Offered
        );
        var saved = await settings.SubmitAsync(
            owner,
            "/admin/bear-hunt",
            Changes(
                ("BearHuntRecentHunts", "7"),
                ("BearHuntTopCount", "4"),
                ("BearHuntMinHunts", "3"),
                ("BearHuntFrontRows", "3"),
                ("BearHuntUnreliableBelowPercent", "55"),
                ("BearHuntPromotionAttendancePercent", "85"),
                ("BearHuntPromotionGrowthPercent", "6"),
                ("BearHuntImportMaxRows", "150"),
                ("BearHuntImportMaxKb", "96"),
                ("BearHuntIntro", "Hunts every Friday")
            )
        );
        Assert.Equal("/admin/bear-hunt?done=saved", saved.Headers.Location!.OriginalString);
        var s = await env.Get<ISiteSettingsService>().GetAsync();
        Assert.Equal(
            (7, 4, 3, 3, 55, 85, 6, 150, 96, "Hunts every Friday"),
            (
                s.BearHuntRecentHunts,
                s.BearHuntTopCount,
                s.BearHuntMinHunts,
                s.BearHuntFrontRows,
                s.BearHuntUnreliableBelowPercent,
                s.BearHuntPromotionAttendancePercent,
                s.BearHuntPromotionGrowthPercent,
                s.BearHuntImportMaxRows,
                s.BearHuntImportMaxKb,
                s.BearHuntIntro
            )
        );
    }

    [Fact]
    public async Task The_hunt_page_forms_save_details_entries_and_removals()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var settings = await env.Get<ISiteSettingsService>().GetAsync();
        var hunt = await store.CreateAsync(new DateTime(2026, 12, 18, 20, 0, 0), 1, "First", null);
        await store.AddAsync(hunt.Id, "Ann", null, settings);
        await store.AddAsync(hunt.Id, "Bo", "222222222", settings);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var url = $"/admin/bear-hunt/{hunt.Id}";
        async Task<string> Page() => await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        var html = await Page();

        var details = One(html, url + "/details");
        Assert.Equal(Sorted("huntUtc", "trap", "note"), details.Offered);
        await details.SubmitAsync(owner, url, Changes(("huntUtc", "2026-12-19T21:15"), ("trap", "2"), ("note", "Moved")));
        var moved = (await store.GetAsync(hunt.Id))!;
        Assert.Equal((new DateTime(2026, 12, 19, 21, 15, 0), 2, "Moved"), (moved.HuntUtc, moved.Trap, moved.Note));

        var add = One(html, url + "/add");
        Assert.Equal(Sorted("name", "governorId"), add.Offered);
        await add.SubmitAsync(owner, url, Changes(("name", "Cy"), ("governorId", "333333333")));
        Assert.Contains(await store.EntriesAsync(hunt.Id), e => e.Name == "Cy" && e.GovernorId == "333333333");

        // The results table is one form: every row's boxes, selects and numbers go together.
        html = await Page();
        var entries = One(html, url + "/entries");
        Assert.Equal(
            Sorted(
                "e[0].Id",
                "e[0].Expected",
                "e[0].Joined",
                "e[0].Damage",
                "e[0].Rank",
                "e[0].Row",
                "e[1].Id",
                "e[1].Expected",
                "e[1].Joined",
                "e[1].Damage",
                "e[1].Rank",
                "e[1].Row",
                "e[2].Id",
                "e[2].Expected",
                "e[2].Joined",
                "e[2].Damage",
                "e[2].Rank",
                "e[2].Row"
            ),
            entries.Offered
        );
        var ann = (await store.EntriesAsync(hunt.Id)).Single(e => e.Name == "Ann");
        var at = Enumerable.Range(0, 3).Single(i => entries.ValueOf($"e[{i}].Id") == Id(ann.Id));
        var saved = await entries.SubmitAsync(
            owner,
            url,
            Changes(($"e[{at}].Joined", "yes"), ($"e[{at}].Damage", "1.5B"), ($"e[{at}].Rank", "2"), ($"e[{at}].Row", "3"))
        );
        Assert.EndsWith("?done=updated#results", saved.Headers.Location!.OriginalString);
        var after = (await store.EntriesAsync(hunt.Id)).Single(e => e.Id == ann.Id);
        Assert.Equal(((bool?)true, (long?)1_500_000_000, (int?)2, (int?)3), (after.Joined, after.Damage, after.Rank, after.Row));
        Assert.Equal(2, (await store.EntriesAsync(hunt.Id)).Count(e => e.Id != ann.Id && e.Joined is null)); // untouched rows stay as they were

        var before = (await store.EntriesAsync(hunt.Id)).Count;
        await One(html, url + "/add-alliance").SubmitAsync(owner, url);
        Assert.True((await store.EntriesAsync(hunt.Id)).Count >= before);

        var bo = (await store.EntriesAsync(hunt.Id)).Single(e => e.Name == "Bo");
        var removeEntry = One(html, $"{url}/entries/{bo.Id}/remove");
        Assert.True(removeEntry.InsideConfirm);
        await removeEntry.SubmitAsync(owner, url);
        Assert.DoesNotContain(await store.EntriesAsync(hunt.Id), e => e.Id == bo.Id);

        var delete = One(html, url + "/delete");
        Assert.True(delete.InsideConfirm);
        await delete.SubmitAsync(owner, url);
        Assert.Null(await store.GetAsync(hunt.Id));
    }

    [Fact]
    public async Task The_import_forms_read_a_paste_remap_it_and_save_the_chosen_columns()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var url = $"/admin/bear-hunt/{hunt.Id}/import";
        var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

        var upload = One(html, url);
        Assert.Equal(Sorted("file", "text"), upload.Offered); // the file box is posted as a multipart part; the page tests send the pasted text
        var preview = await upload.SubmitAsync(owner, url, Changes(("text", "Name\tDamage\tRow\nDee\t2B\t4\nEli\t300M\t1")));
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var previewHtml = await preview.Content.ReadAsStringAsync();

        var form = One(previewHtml, url + "/save");
        Assert.Equal(Sorted("data", "HeaderRow", "Name", "GovernorId", "Damage", "Rank", "Row", "Joined"), form.Offered);

        // "Update preview" is a second button of the same form with its own address: it re-reads the paste with the chosen columns.
        var remap = await form.SubmitAsync(owner, url, Changes(("Rank", form.ValueOf("Row"))), action: url + "/preview");
        Assert.Equal(HttpStatusCode.OK, remap.StatusCode);
        Assert.Contains("data-import-preview", await remap.Content.ReadAsStringAsync());

        var saved = await form.SubmitAsync(owner, url);
        Assert.EndsWith("?done=imported#results", saved.Headers.Location!.OriginalString);
        var entries = await store.EntriesAsync(hunt.Id);
        Assert.Equal(
            ((long?)2_000_000_000, (int?)4),
            (entries.Single(e => e.Name == "Dee").Damage, entries.Single(e => e.Name == "Dee").Row)
        );
        Assert.Equal((long?)300_000_000, entries.Single(e => e.Name == "Eli").Damage);
    }
}
