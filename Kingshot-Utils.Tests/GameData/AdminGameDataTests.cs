using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.GameData;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.GameData;

/// <summary>The game-data admin pages against the real database: the grid, the source line, the CSV export and the two-step import, and who may change what.</summary>
public sealed partial class AdminGameDataTests
{
    private const string Slug = "gd-test";
    private const string TableUrl = "/admin/game-data/" + Slug;

    private static async Task SeedAsync(SiteFactory f, DateOnly? checkedOn = null)
    {
        var columns = new GameColumn[]
        {
            new("n", GameColumnTypes.Long, Required: true),
            new("label", GameColumnTypes.Text),
            new("flag", GameColumnTypes.Bool),
            new("secs", GameColumnTypes.Seconds, Unit: "s"),
        };
        var rows = new List<GameRowDraft>
        {
            new("a", new Dictionary<string, object?> { ["n"] = 1L, ["label"] = "=SUM(1)", ["flag"] = true, ["secs"] = 60L }),
            new("b", new Dictionary<string, object?> { ["n"] = 2L, ["label"] = "plain", ["flag"] = null, ["secs"] = null }),
        };
        await f.Services.GetRequiredService<GameDataStore>().SaveAsync(
            new GameTableDraft(Slug, new Dictionary<string, string> { ["en"] = "Test table", ["ar"] = "جدول تجريبي" }, null, columns, "A source", "https://example.com/src", checkedOn, "owner note", 99, rows),
            "seed");
    }

    private static async Task<string> BodyAsync(HttpResponseMessage res) => await res.Content.ReadAsStringAsync();

    private static Task<HttpResponseMessage> UploadAsync(AdminSession admin, string csv, string slug = Slug) =>
        admin.PostFileAsync($"/admin/game-data/{slug}/import", $"/admin/game-data/{slug}/import", [], "file", Encoding.UTF8.GetBytes(csv), "t.csv");

    [GeneratedRegex("name=\"token\" value=\"([0-9A-F]+)\"")]
    private static partial Regex TokenField();

    private static async Task<GameTable> LoadAsync(SiteFactory f) => (await f.Services.GetRequiredService<GameDataStore>().LoadAsync(Slug))!;

    [Fact]
    public async Task The_list_shows_every_table_with_its_rows_and_status()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var admin = await AdminSession.SignedInAsync(f);
        var html = await BodyAsync(await admin.GetAsync("/admin/game-data"));
        Assert.Contains("data-game-table=\"building-costs\"", html);
        Assert.Contains("data-game-table=\"gd-test\" data-status=\"NeverChecked\"", html);
        Assert.Contains("Never checked", html);
        Assert.Contains("data-settings-group=\"gamedata\"", html);
        Assert.Contains("href=\"/admin/game-data\"", html); // the menu
    }

    [Fact]
    public async Task A_table_that_is_not_there_is_a_404_and_visitors_cannot_open_the_pages()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/admin/game-data/nope")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync("/admin/game-data/nope/export.csv")).StatusCode);
        var anon = new AdminSession(f);
        Assert.NotEqual(HttpStatusCode.OK, (await anon.GetAsync("/admin/game-data")).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await anon.GetAsync(TableUrl + "/export.csv")).StatusCode);
    }

    [Fact]
    public async Task The_owner_adds_edits_and_deletes_rows_and_each_change_reaches_the_history_and_the_cache()
    {
        using var f = new SiteFactory();
        await SeedAsync(f, new DateOnly(2026, 12, 1));
        var admin = await AdminSession.SignedInAsync(f);
        var data = f.Services.GetRequiredService<IGameData>();
        Assert.Equal(1L, (await data.RowAsync(Slug, "a"))!.Long("n")); // warms the cache

        var add = await admin.PostFormAsync(TableUrl, TableUrl + "/rows", new() { ["originalKey"] = "", ["rowKey"] = "c", ["cell:n"] = "3", ["cell:label"] = "new", ["cell:flag"] = "false", ["cell:secs"] = "" });
        Assert.Equal(HttpStatusCode.Redirect, add.StatusCode);
        Assert.Equal(3L, (await data.RowAsync(Slug, "c"))!.Long("n"));

        var edit = await admin.PostFormAsync(TableUrl + "?edit=a", TableUrl + "/rows", new() { ["originalKey"] = "a", ["rowKey"] = "a", ["cell:n"] = "10", ["cell:label"] = "x", ["cell:flag"] = "true", ["cell:secs"] = "90" });
        Assert.Equal(HttpStatusCode.Redirect, edit.StatusCode);
        Assert.Equal(10L, (await data.RowAsync(Slug, "a"))!.Long("n")); // the cached copy was dropped

        var del = await admin.PostFormAsync(TableUrl, TableUrl + "/rows/delete", new() { ["rowKey"] = "b" });
        Assert.Equal(HttpStatusCode.Redirect, del.StatusCode);
        Assert.Null(await data.RowAsync(Slug, "b"));

        var table = await LoadAsync(f);
        Assert.Equal(["a", "c"], table.Rows.Select(r => r.RowKey));
        var history = await f.Services.GetRequiredService<GameDataStore>().HistoryAsync(table.Id, 50);
        // newest first, and the owner's changes after the seed's own lines
        Assert.Equal(["b:Removed", "a:Changed", "c:Added"], history.Take(3).Select(h => h.RowKey + ":" + h.Kind));
        Assert.Contains(history, h => h.RowKey == "a" && h.Changes.Any(c => c.Column == "n" && c.Old == "1" && c.New == "10"));

        var page = await BodyAsync(await admin.GetAsync(TableUrl));
        Assert.Contains("data-game-history=\"Removed\"", page);
        Assert.Contains("n: 1 → 10", page);
    }

    [Fact]
    public async Task A_bad_row_is_shown_again_with_its_errors_and_nothing_is_saved()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var admin = await AdminSession.SignedInAsync(f);

        var res = await admin.PostFormAsync(TableUrl, TableUrl + "/rows", new() { ["originalKey"] = "", ["rowKey"] = "z", ["cell:n"] = "abc", ["cell:label"] = "", ["cell:flag"] = "", ["cell:secs"] = "-4" });
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        var html = await BodyAsync(res);
        Assert.Contains("Enter a whole number (digits only).", html);
        Assert.Contains("A duration cannot be negative.", html);
        Assert.Contains("value=\"abc\"", html);

        var taken = await BodyAsync(await admin.PostFormAsync(TableUrl, TableUrl + "/rows", new() { ["originalKey"] = "", ["rowKey"] = "A", ["cell:n"] = "5", ["cell:label"] = "", ["cell:flag"] = "", ["cell:secs"] = "" }));
        Assert.Contains("A row with this key already exists.", taken);
        Assert.Equal(2, (await LoadAsync(f)).Rows.Count);
    }

    [Fact]
    public async Task The_source_is_saved_checked_and_an_old_date_shows_the_warning()
    {
        using var f = new SiteFactory();
        await SeedAsync(f, new DateOnly(2020, 1, 1));
        var admin = await AdminSession.SignedInAsync(f);
        var html = await BodyAsync(await admin.GetAsync(TableUrl));
        Assert.Contains("data-game-stale=\"older\"", html);

        var bad = await BodyAsync(await admin.PostFormAsync(TableUrl, TableUrl + "/source", new() { ["SourceText"] = "S", ["SourceUrl"] = "javascript:alert(1)", ["CheckedOn"] = "yesterday", ["LicenseNote"] = "" }));
        Assert.Contains("Enter a link that starts with http", bad);
        Assert.Contains("Enter a date as year-month-day.", bad);
        Assert.Equal("A source", (await LoadAsync(f)).SourceText);

        var today = DateTime.UtcNow.ToString("yyyy-MM-dd");
        var ok = await admin.PostFormAsync(TableUrl, TableUrl + "/source", new() { ["SourceText"] = "New source", ["SourceUrl"] = "https://example.org/x", ["CheckedOn"] = today, ["LicenseNote"] = "ours" });
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        var table = await LoadAsync(f);
        Assert.Equal(("New source", "https://example.org/x", "ours"), (table.SourceText, table.SourceUrl, table.LicenseNote));
        Assert.Equal(2, table.Rows.Count); // rows untouched
        Assert.DoesNotContain("data-game-stale", await BodyAsync(await admin.GetAsync(TableUrl)));
        var source = await f.Services.GetRequiredService<IGameData>().SourceOfAsync(Slug);
        Assert.Equal("New source", source.Text);
    }

    [Fact]
    public async Task Export_is_a_csv_download_with_formulas_defused()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var admin = await AdminSession.SignedInAsync(f);
        var res = await admin.GetAsync(TableUrl + "/export.csv");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("text/csv", res.Content.Headers.ContentType!.MediaType);
        Assert.Equal("gd-test.csv", res.Content.Headers.ContentDisposition!.FileName);
        var csv = Encoding.UTF8.GetString(await res.Content.ReadAsByteArrayAsync()).TrimStart('\uFEFF');
        Assert.Equal("row_key,n,label,flag,secs\r\na,1,'=SUM(1),true,60\r\nb,2,plain,,\r\n", csv);
    }

    [Fact]
    public async Task Import_previews_counts_then_applies_everything_and_writes_the_history()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var admin = await AdminSession.SignedInAsync(f);
        var store = f.Services.GetRequiredService<GameDataStore>();
        var before = (await store.HistoryAsync((await LoadAsync(f)).Id, 100)).Count;

        var csv = "row_key,n,label,flag,secs\r\na,1,'=SUM(1),true,60\r\nb,20,plain,,\r\nc,3,hello,false,5\r\nd,4,,,\r\n";
        var preview = await UploadAsync(admin, csv);
        Assert.Equal(HttpStatusCode.OK, preview.StatusCode);
        var html = await BodyAsync(preview);
        Assert.Matches("data-stat=\"added\".*?>2<", html.Replace("\r\n", " ").Replace("\n", " "));
        Assert.Contains("data-game-import-apply", html);
        Assert.Equal(2, (await LoadAsync(f)).Rows.Count); // nothing saved yet
        var token = TokenField().Match(html).Groups[1].Value;

        var apply = await admin.PostFormAsync(TableUrl + "/import", TableUrl + "/import/apply", new() { ["token"] = token });
        Assert.Equal(HttpStatusCode.Redirect, apply.StatusCode);
        var table = await LoadAsync(f);
        Assert.Equal(["a", "b", "c", "d"], table.Rows.Select(r => r.RowKey));
        Assert.Equal(20L, table.Row("b")!.Long("n"));
        Assert.Equal("=SUM(1)", table.Row("a")!.Text("label")); // the apostrophe marker is not data
        var history = await store.HistoryAsync(table.Id, 100);
        Assert.Equal(before + 3, history.Count); // b changed, c and d added, a unchanged
        Assert.Equal(1, history.Take(3).Count(h => h.Kind == GameHistoryKind.Changed));

        // The token is single use.
        var again = await BodyAsync(await admin.PostFormAsync(TableUrl + "/import", TableUrl + "/import/apply", new() { ["token"] = token }));
        Assert.Contains("data-import-error=\"Expired\"", again);
    }

    [Fact]
    public async Task One_invalid_row_blocks_the_whole_file_and_even_a_forged_apply_saves_nothing()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var admin = await AdminSession.SignedInAsync(f);

        var html = await BodyAsync(await UploadAsync(admin, "row_key,n,label,flag,secs\r\nok,5,,,\r\nbad,x,,,\r\n"));
        Assert.Contains("data-import-blocked=\"true\"", html);
        Assert.Contains("data-import-row=\"3\"", html);
        Assert.DoesNotContain("data-game-import-apply", html);

        // An invalid file shows no Apply button and no token; a made-up token is refused too.
        var token = TokenField().Match(html).Groups[1].Value;
        Assert.Empty(token);
        var forged = await BodyAsync(await admin.PostFormAsync(TableUrl + "/import", TableUrl + "/import/apply", new() { ["token"] = "00000000000000000000000000000000" }));
        Assert.Contains("data-import-error=\"Expired\"", forged);
        Assert.Equal(2, (await LoadAsync(f)).Rows.Count);
    }

    [Fact]
    public async Task A_wrong_header_a_big_file_and_too_many_rows_are_refused_by_the_settings()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var admin = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISettings>();

        Assert.Contains("data-import-error=\"MissingColumn\"", await BodyAsync(await UploadAsync(admin, "row_key,n\r\na,1\r\n")));

        await settings.SetAsync(GameDataSettings.ImportMaxRows.Key, "10", "test");
        var many = "row_key,n,label,flag,secs\r\n" + string.Concat(Enumerable.Range(1, 11).Select(i => $"k{i},{i},,,\r\n"));
        Assert.Contains("data-import-error=\"TooManyRows\"", await BodyAsync(await UploadAsync(admin, many)));

        await settings.SetAsync(GameDataSettings.ImportMaxKb.Key, "16", "test");
        var big = "row_key,n,label,flag,secs\r\nk,1," + new string('x', 17 * 1024) + ",,\r\n";
        Assert.Contains("data-import-error=\"TooLarge\"", await BodyAsync(await UploadAsync(admin, big)));
        Assert.Equal(2, (await LoadAsync(f)).Rows.Count);
    }

    [Fact]
    public async Task The_grid_pages_by_the_setting()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var settings = f.Services.GetRequiredService<ISettings>();
        await settings.SetAsync(GameDataSettings.GridPageRows.Key, "10", "test");
        var store = f.Services.GetRequiredService<GameDataStore>();
        var table = await LoadAsync(f);
        var rows = Enumerable.Range(1, 25).Select(i => new GameRowDraft("r" + i.ToString("00"), new Dictionary<string, object?> { ["n"] = (long)i })).ToList();
        await store.SaveAsync(GameDataEditor.Draft(table, rows), "seed");
        var admin = await AdminSession.SignedInAsync(f);

        var first = await BodyAsync(await admin.GetAsync(TableUrl));
        Assert.Equal(10, Regex.Matches(first, "data-game-row=\"").Count);
        Assert.Contains("data-game-row=\"r10\"", first);
        var third = await BodyAsync(await admin.GetAsync(TableUrl + "?page=3"));
        Assert.Equal(5, Regex.Matches(third, "data-game-row=\"").Count);
    }

    [Fact]
    public async Task A_table_without_rows_says_what_to_do()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var table = await LoadAsync(f);
        await f.Services.GetRequiredService<GameDataStore>().SaveAsync(GameDataEditor.Draft(table, []), "seed");
        var html = await BodyAsync(await (await AdminSession.SignedInAsync(f)).GetAsync(TableUrl));
        Assert.Contains("This table has no rows. Import a CSV or add rows by hand.", html);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_manager_reads_the_tables_and_exports_but_can_change_nothing(bool canChange)
    {
        using var f = NewFactory();
        await SeedAsync(f);
        await OwnerAsync(f);
        await f.Services.GetRequiredService<ManagerAccess>().SetSwitchesAsync(true, canChange);
        var identity = new ExternalIdentity("Google", "mgr-gd", "Manager Mona", null, false, null);
        var created = (SignInOutcome.Created)await f.Services.GetRequiredService<AccountService>().SignInExternalAsync(identity);
        await f.Services.GetRequiredService<AccountService>().SetManagerAsync(created.User.Id, true);
        var mgr = await UserSession.SignedInAsync(f, identity);

        var list = await mgr.GetAsync("/admin/game-data");
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        var html = await BodyAsync(await mgr.GetAsync(TableUrl));
        Assert.Contains("data-game-row=\"a\"", html);
        Assert.Contains("data-game-export", html);
        Assert.DoesNotContain("data-game-import-link", html);
        Assert.DoesNotContain("data-game-edit", html);
        Assert.DoesNotContain("data-game-delete", html);
        Assert.DoesNotContain("data-game-row-form", html);
        Assert.DoesNotContain("type=\"submit\"", Regex.Matches(html, "<form\\b[^>]*action=\"/admin/game-data.*?</form>", RegexOptions.Singleline).Select(m => m.Value).Aggregate("", (a, b) => a + b), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, (await mgr.GetAsync(TableUrl + "/export.csv")).StatusCode);

        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.GetAsync(TableUrl + "/import")).StatusCode);
        var row = await mgr.PostFormAsync(TableUrl, TableUrl + "/rows", new() { ["originalKey"] = "", ["rowKey"] = "m", ["cell:n"] = "1" });
        Assert.Equal(HttpStatusCode.Forbidden, row.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.PostFormAsync(TableUrl, TableUrl + "/rows/delete", new() { ["rowKey"] = "a" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await mgr.PostFormAsync(TableUrl, TableUrl + "/source", new() { ["SourceText"] = "x" })).StatusCode);
        Assert.Equal(2, (await LoadAsync(f)).Rows.Count);
    }

    [Fact]
    public async Task The_pages_render_in_arabic_without_leaking_resource_keys()
    {
        using var f = new SiteFactory();
        await SeedAsync(f);
        var admin = await AdminSession.SignedInAsync(f);
        admin.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");
        var list = await BodyAsync(await admin.GetAsync("/admin/game-data"));
        Assert.Contains("بيانات اللعبة", list);
        Assert.Contains("جدول تجريبي", list);
        Assert.DoesNotContain("Admin.GameData.", list);
        foreach (var url in new[] { TableUrl, TableUrl + "?edit=a", TableUrl + "/import" })
        {
            var html = await BodyAsync(await admin.GetAsync(url));
            Assert.DoesNotContain("Admin.GameData.", html);
            Assert.DoesNotContain("Settings.GameData.", html);
        }
    }
}
