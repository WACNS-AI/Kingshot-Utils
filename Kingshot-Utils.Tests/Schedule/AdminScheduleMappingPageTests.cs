using System.Globalization;
using System.Net;
using Kingshot_Utils.Features.Schedule;
using Kingshot_Utils.MightPulse.Dtos;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Events;

namespace Kingshot_Utils.Tests.Schedule;

/// <summary>The owner's schedule-mapping page: add, test, order, remove, dismiss. Needs MySQL.</summary>
public class AdminScheduleMappingPageTests
{
    private const string Url = "/admin/schedule-mapping";

    private static async Task<(EventsEnv Env, AdminSession Owner)> StartAsync()
    {
        var env = new EventsEnv();
        await env.Home();
        return (env, await AdminSession.SignedInAsync(env.Site));
    }

    private static async Task<string> BodyAsync(AdminSession owner, string url = Url) => await (await owner.GetAsync(url)).Content.ReadAsStringAsync();

    private static Dictionary<string, string> Fields(long typeId, string pattern, string kind = "exact") =>
        new()
        {
            ["Pattern"] = pattern,
            ["MatchKind"] = kind,
            ["EventTypeId"] = typeId.ToString(CultureInfo.InvariantCulture),
            ["CreateEvent"] = "true",
            ["Enabled"] = "true",
        };

    [Fact]
    public async Task The_page_is_owner_only_and_empty_states_say_so()
    {
        var (env, owner) = await StartAsync();
        using (env)
        {
            using var anonymous = env.Site.CreateClient(new() { AllowAutoRedirect = false });
            Assert.NotEqual(HttpStatusCode.OK, (await anonymous.GetAsync(Url)).StatusCode);

            var html = await BodyAsync(owner);
            Assert.Contains("data-mappings-empty", html);
            Assert.Contains("data-unmapped-empty", html);
            Assert.Contains("Every API event seen is mapped.", html);
        }
    }

    [Fact]
    public async Task Adding_a_mapping_saves_it_and_the_test_box_finds_it()
    {
        var (env, owner) = await StartAsync();
        using (env)
        {
            var type = await env.TypeAsync("bear-hunt");
            var added = await owner.PostFormAsync(Url, Url, Fields(type.Id, "Bear Hunt"));
            Assert.Equal(HttpStatusCode.Redirect, added.StatusCode);
            Assert.Equal("Bear Hunt", Assert.Single(await env.Get<ScheduleMappingStore>().AllAsync()).Pattern);

            var hit = await BodyAsync(owner, Url + "?test=%20BEAR%20%20hunt");
            Assert.Contains("data-mapping-test-result=\"match\"", hit);
            var miss = await BodyAsync(owner, Url + "?test=Swordland");
            Assert.Contains("data-mapping-test-result=\"none\"", miss);
        }
    }

    [Fact]
    public async Task A_bad_regex_or_a_missing_type_is_refused_and_saves_nothing()
    {
        var (env, owner) = await StartAsync();
        using (env)
        {
            var type = await env.TypeAsync("bear-hunt");
            var bad = await owner.PostFormAsync(Url, Url, Fields(type.Id, "(unclosed", "regex"));
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Contains("data-admin-errors=\"Regex\"", await bad.Content.ReadAsStringAsync());

            var noType = await owner.PostFormAsync(Url, Url, Fields(999_999, "Bear Hunt"));
            Assert.Equal(HttpStatusCode.BadRequest, noType.StatusCode);
            Assert.Empty(await env.Get<ScheduleMappingStore>().AllAsync());
        }
    }

    [Fact]
    public async Task Edit_order_and_remove_work_and_the_resolver_forgets_at_once()
    {
        var (env, owner) = await StartAsync();
        using (env)
        {
            var type = await env.TypeAsync("bear-hunt");
            await owner.PostFormAsync(Url, Url, Fields(type.Id, "first"));
            await owner.PostFormAsync(Url, Url, Fields(type.Id, "second"));
            var store = env.Get<ScheduleMappingStore>();
            var ids = (await store.AllAsync()).Select(m => m.Id).ToList();

            var moved = await owner.PostFormAsync(Url, $"{Url}/{ids[1]}/move", new() { ["direction"] = "up" });
            Assert.Equal(HttpStatusCode.Redirect, moved.StatusCode);
            Assert.Equal(["second", "first"], (await store.AllAsync()).Select(m => m.Pattern));

            var saved = await owner.PostFormAsync($"{Url}?edit={ids[0]}", $"{Url}/{ids[0]}", Fields(type.Id, "first renamed", "contains"));
            Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
            var first = (await store.GetAsync(ids[0]))!;
            Assert.Equal(("first renamed", MappingMatchKind.Contains), (first.Pattern, first.MatchKind));

            var removed = await owner.PostFormAsync(Url, $"{Url}/{ids[1]}/remove", []);
            Assert.Equal(HttpStatusCode.Redirect, removed.StatusCode);
            Assert.Equal(ids[0], Assert.Single(await store.AllAsync()).Id);
        }
    }

    [Fact]
    public async Task An_unmapped_name_is_listed_with_an_add_link_and_can_be_dismissed()
    {
        var (env, owner) = await StartAsync();
        using (env)
        {
            var start = new DateTimeOffset(env.Now.AddDays(2)).ToUnixTimeSeconds();
            env.MightPulse.Events.Returns(
                new KingdomEventsDto { Ok = true, Categories = [new EventCategoryDto { Name = "Kingdom", Events = [new KingdomEventDto { Name = "Mystery Event", BeginTs = start }] }] }
            );
            await env.Get<ScheduleMappingJob>().RunAsync(env.Now, default);

            var html = await BodyAsync(owner);
            Assert.Contains("data-unmapped=\"mystery event\"", html);
            Assert.Contains("?pattern=mystery%20event#mapping-form", html);
            // The link prefills the form.
            Assert.Contains("value=\"mystery event\"", await BodyAsync(owner, Url + "?pattern=mystery%20event"));

            var dismissed = await owner.PostFormAsync(Url, $"{Url}/unmapped/dismiss", new() { ["nameKey"] = "mystery event", ["kid"] = "1241" });
            Assert.Equal(HttpStatusCode.Redirect, dismissed.StatusCode);
            Assert.DoesNotContain("data-unmapped=\"mystery event\"", await BodyAsync(owner));
        }
    }

    [Fact]
    public async Task The_arabic_page_shows_no_resource_key()
    {
        var (env, owner) = await StartAsync();
        using (env)
        {
            owner.SetCookie(".AspNetCore.Culture", "c%3Dar%7Cuic%3Dar");
            var html = await BodyAsync(owner);
            Assert.DoesNotContain("Admin.ScheduleMapping.", html);
            Assert.DoesNotContain("Settings.Schedule.", html);
            Assert.Contains("ربط الجدول", html);
        }
    }

    [Fact]
    public async Task The_page_is_in_the_community_menu()
    {
        var (env, owner) = await StartAsync();
        using (env)
        {
            Assert.Equal("community", Kingshot_Utils.Admin.AdminNavigation.CategoryOf("schedulemapping").Id);
            Assert.Contains("href=\"/admin/schedule-mapping\"", await BodyAsync(owner, "/admin/event-types"));
        }
    }
}
