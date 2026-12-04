using System.Globalization;
using System.Net;
using Kingshot_Utils.BearHunt;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Events;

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

        var create = RenderedForm.Find(html, "/admin/bear-hunt");
        Assert.Equal(Sorted("source", "eventId", "huntUtc", "trap", "note"), create.Offered);
        var created = await create
            .With("source", "empty")
            .With("huntUtc", "2026-12-18T20:00")
            .With("trap", "2")
            .With("note", "Second trap")
            .PostAsync(owner, "/admin/bear-hunt");
        Assert.EndsWith("?done=created", created.Headers.Location!.OriginalString);
        var hunt = Assert.Single(await env.Get<BearHuntStore>().RecentAsync(5));
        Assert.Equal((new DateTime(2026, 12, 18, 20, 0, 0), 2, "Second trap"), (hunt.HuntUtc, hunt.Trap, hunt.Note));

        var settings = RenderedForm.Find(html, "/admin/bear-hunt/settings");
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
        var saved = await settings
            .With("BearHuntRecentHunts", "7")
            .With("BearHuntTopCount", "4")
            .With("BearHuntMinHunts", "3")
            .With("BearHuntFrontRows", "3")
            .With("BearHuntUnreliableBelowPercent", "55")
            .With("BearHuntPromotionAttendancePercent", "85")
            .With("BearHuntPromotionGrowthPercent", "6")
            .With("BearHuntImportMaxRows", "150")
            .With("BearHuntImportMaxKb", "96")
            .With("BearHuntIntro", "Hunts every Friday")
            .PostAsync(owner, "/admin/bear-hunt");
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
        var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

        var details = RenderedForm.Find(html, url + "/details");
        Assert.Equal(Sorted("huntUtc", "trap", "note"), details.Offered);
        await details.With("huntUtc", "2026-12-19T21:15").With("trap", "2").With("note", "Moved").PostAsync(owner, url);
        var moved = (await store.GetAsync(hunt.Id))!;
        Assert.Equal((new DateTime(2026, 12, 19, 21, 15, 0), 2, "Moved"), (moved.HuntUtc, moved.Trap, moved.Note));

        var add = RenderedForm.Find(html, url + "/add");
        Assert.Equal(Sorted("name", "governorId"), add.Offered);
        await add.With("name", "Cy").With("governorId", "333333333").PostAsync(owner, url);
        Assert.Contains(await store.EntriesAsync(hunt.Id), e => e.Name == "Cy" && e.GovernorId == "333333333");

        // The results table is one form: every row's boxes, selects and numbers go together.
        html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();
        var entries = RenderedForm.Find(html, url + "/entries");
        Assert.Equal(
            Sorted(
                "e[0].Id", "e[0].Expected", "e[0].Joined", "e[0].Damage", "e[0].Rank", "e[0].Row",
                "e[1].Id", "e[1].Expected", "e[1].Joined", "e[1].Damage", "e[1].Rank", "e[1].Row",
                "e[2].Id", "e[2].Expected", "e[2].Joined", "e[2].Damage", "e[2].Rank", "e[2].Row"
            ),
            entries.Offered
        );
        var ann = (await store.EntriesAsync(hunt.Id)).Single(e => e.Name == "Ann");
        var at = Enumerable.Range(0, 3).Single(i => entries.Value($"e[{i}].Id") == Id(ann.Id));
        var saved = await entries
            .With($"e[{at}].Joined", "yes")
            .With($"e[{at}].Damage", "1.5B")
            .With($"e[{at}].Rank", "2")
            .With($"e[{at}].Row", "3")
            .PostAsync(owner, url);
        Assert.EndsWith("?done=updated#results", saved.Headers.Location!.OriginalString);
        var after = (await store.EntriesAsync(hunt.Id)).Single(e => e.Id == ann.Id);
        Assert.Equal(((bool?)true, (long?)1_500_000_000, (int?)2, (int?)3), (after.Joined, after.Damage, after.Rank, after.Row));
        Assert.Equal(2, (await store.EntriesAsync(hunt.Id)).Count(e => e.Id != ann.Id && e.Joined is null)); // untouched rows stay as they were

        var add2 = await RenderedForm.Find(html, url + "/add-alliance").PostAsync(owner, url);
        Assert.Equal(HttpStatusCode.Redirect, add2.StatusCode);

        var bo = (await store.EntriesAsync(hunt.Id)).Single(e => e.Name == "Bo");
        await RenderedForm.Find(html, $"{url}/entries/{bo.Id}/remove").PostAsync(owner, url);
        Assert.DoesNotContain(await store.EntriesAsync(hunt.Id), e => e.Id == bo.Id);

        await RenderedForm.Find(html, url + "/delete").PostAsync(owner, url);
        Assert.Null(await store.GetAsync(hunt.Id));
    }

    [Fact]
    public async Task The_import_forms_read_a_paste_and_save_the_chosen_columns()
    {
        using var env = new EventsEnv();
        var store = env.Get<BearHuntStore>();
        var hunt = await store.CreateAsync(env.Now, null, null, null);
        var owner = await AdminSession.SignedInAsync(env.Site);
        var url = $"/admin/bear-hunt/{hunt.Id}/import";
        var html = await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

        var upload = RenderedForm.Find(html, url);
        Assert.Equal(Sorted("text"), upload.Offered); // the file box is a file input: a browser sends it as a part, not a field
        var preview = await upload.With("text", "Name\tDamage\tRow\nDee\t2B\t4\nEli\t300M\t1").PostAsync(owner, url);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var previewHtml = await preview.Content.ReadAsStringAsync();

        var form = RenderedForm.Find(previewHtml, url + "/save");
        Assert.Equal(Sorted("data", "HeaderRow", "Name", "GovernorId", "Damage", "Rank", "Row", "Joined"), form.Offered);
        var saved = await form.PostAsync(owner, url);
        Assert.EndsWith("?done=imported#results", saved.Headers.Location!.OriginalString);
        var entries = await store.EntriesAsync(hunt.Id);
        Assert.Equal(((long?)2_000_000_000, (int?)4), (entries.Single(e => e.Name == "Dee").Damage, entries.Single(e => e.Name == "Dee").Row));
        Assert.Equal((long?)300_000_000, entries.Single(e => e.Name == "Eli").Damage);
    }
}
