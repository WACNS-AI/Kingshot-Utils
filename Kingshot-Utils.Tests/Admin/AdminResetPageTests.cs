using System.Net;
using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.Data.Reset;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class AdminResetPageTests
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private sealed class RecordingFactoryReset : IFactoryReset
    {
        public readonly List<string> Actors = [];

        public Task RunAsync(string actor, CancellationToken ct = default)
        {
            Actors.Add(actor);
            return Task.CompletedTask;
        }
    }

    private static async Task SeedAsync(IMySqlDb db)
    {
        await db.ExecuteAsync(
            "INSERT INTO stored_resources (resource_key, kind, payload, status, fetched_utc) VALUES ('alliance:1:A', 'alliance', '{}', 'Ok', UTC_TIMESTAMP(6))"
        );
        await db.ExecuteAsync(
            "INSERT INTO gift_codes (code, status, first_seen_utc, origin) VALUES ('SEED1', 'active', UTC_TIMESTAMP(6), 'owner')"
        );
        await db.ExecuteAsync(
            "INSERT INTO users (id, display_name, security_stamp, created_utc) VALUES (7, 'Member', REPEAT('a', 32), UTC_TIMESTAMP(6))"
        );
    }

    private static Task<long> Count(IMySqlDb db, string table) => db.ExecuteScalarAsync<long>($"SELECT COUNT(*) FROM `{table}`");

    [Fact]
    public async Task Only_the_owner_gets_in()
    {
        using var f = TestSignInStartupFilter.UseTestSignIn(new SiteFactory());
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedAsync(db);

        var anon = new UserSession(f);
        Assert.Equal(HttpStatusCode.Redirect, (await anon.GetAsync("/admin/data/reset")).StatusCode);
        Assert.Equal(HttpStatusCode.Redirect, (await anon.GetAsync("/admin/data/reset/status")).StatusCode);

        var user = await UserSession.SignedInAsync(f, SignInFlowTests.Id("Google", "plain", name: "Plain"));
        var page = await user.GetAsync("/admin/data/reset");
        Assert.NotEqual(HttpStatusCode.OK, page.StatusCode);
        var post = await user.PostFormAsync("/account", "/admin/data/reset", new() { ["all"] = "on", ["confirm"] = "DELETE" });
        Assert.NotEqual(HttpStatusCode.OK, post.StatusCode);
        Assert.False(post.Headers.Location?.OriginalString.StartsWith("/admin/data/reset", StringComparison.Ordinal) ?? false);

        Assert.Equal(1, await Count(db, "stored_resources"));
    }

    [Fact]
    public async Task The_page_lists_every_group_and_what_is_kept()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.GetAsync("/admin/data/reset");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        foreach (var group in new[] { "GameData", "Logs", "GiftCodes", "Events" })
            Assert.Contains($"data-reset-group=\"{group}\"", html);
        Assert.Contains("data-reset-all", html);
        Assert.Contains("data-reset-status=\"idle\"", html);
        foreach (var kept in new[] { "users", "user_plans", "gift_code_players", "player_removals", "site_settings" })
            Assert.Contains($"<code dir=\"ltr\">{kept}</code>", html);
        Assert.Contains("data-reset-factory", html);
        Assert.Contains("<details class=\"k-confirm k-confirm--danger\"", html);
    }

    [Fact]
    public async Task A_wrong_word_or_no_group_is_a_400_and_touches_nothing()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedAsync(db);
        var owner = await AdminSession.SignedInAsync(f);

        foreach (var word in new[] { "", "delete", "Delete", "DELETE ME", "FACTORY RESET" })
        {
            var res = await owner.PostFormAsync("/admin/data/reset", "/admin/data/reset", new() { ["all"] = "on", ["confirm"] = word });
            Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
        }

        var none = await owner.PostFormAsync("/admin/data/reset", "/admin/data/reset", new() { ["confirm"] = "DELETE" });
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        var unknown = await owner.PostFormAsync(
            "/admin/data/reset",
            "/admin/data/reset",
            new() { ["groups"] = "Users", ["confirm"] = "DELETE" }
        );
        Assert.Equal(HttpStatusCode.BadRequest, unknown.StatusCode);

        Assert.Equal(1, await Count(db, "stored_resources"));
        Assert.Equal(1, await Count(db, "gift_codes"));
        Assert.Equal("Idle", (await f.Services.GetRequiredService<DataReset>().StatusAsync()).State);
    }

    [Fact]
    public async Task Delete_with_a_group_starts_the_wipe_and_empties_only_that_group()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedAsync(db);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync(
            "/admin/data/reset",
            "/admin/data/reset",
            new() { ["groups"] = "GiftCodes", ["confirm"] = "DELETE" }
        );
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Equal("/admin/data/reset?done=started", res.Headers.Location!.OriginalString);
        await f.Services.GetRequiredService<DataReset>().Completion.WaitAsync(Patience);

        Assert.Equal(0, await Count(db, "gift_codes"));
        Assert.Equal(1, await Count(db, "stored_resources"));
        Assert.Equal(1, await Count(db, "users"));
        var page = await (await owner.GetAsync("/admin/data/reset?done=started")).Content.ReadAsStringAsync();
        Assert.Contains("data-admin-done=\"started\"", page);
        Assert.Contains("data-reset-status=\"done\"", page);
    }

    [Fact]
    public async Task All_on_equals_the_four_groups_and_keeps_members()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        await SeedAsync(db);
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/data/reset", "/admin/data/reset", new() { ["all"] = "on", ["confirm"] = "DELETE" });
        Assert.Equal("/admin/data/reset?done=started", res.Headers.Location!.OriginalString);
        var reset = f.Services.GetRequiredService<DataReset>();
        await reset.Completion.WaitAsync(Patience);

        Assert.Equal(["GameData", "Logs", "GiftCodes", "Events"], (await reset.StatusAsync()).Groups);
        Assert.Equal(0, await Count(db, "stored_resources"));
        Assert.Equal(0, await Count(db, "gift_codes"));
        Assert.Equal(1, await Count(db, "users"));
    }

    [Fact]
    public async Task Double_start_gets_an_already_running_notice()
    {
        using var f = new SiteFactory();
        var reset = f.Services.GetRequiredService<DataReset>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reset.BeforeTable = (_, ct) => gate.Task.WaitAsync(ct);
        var owner = await AdminSession.SignedInAsync(f);

        var first = await owner.PostFormAsync(
            "/admin/data/reset",
            "/admin/data/reset",
            new() { ["groups"] = "Events", ["confirm"] = "DELETE" }
        );
        var second = await owner.PostFormAsync(
            "/admin/data/reset",
            "/admin/data/reset",
            new() { ["groups"] = "Events", ["confirm"] = "DELETE" }
        );
        Assert.Equal("/admin/data/reset?done=started", first.Headers.Location!.OriginalString);
        Assert.Equal("/admin/data/reset?done=already", second.Headers.Location!.OriginalString);

        var page = await (await owner.GetAsync("/admin/data/reset")).Content.ReadAsStringAsync();
        Assert.Contains("data-reset-status=\"running\"", page);
        using (var status = JsonDocument.Parse(await (await owner.GetAsync("/admin/data/reset/status")).Content.ReadAsStringAsync()))
            Assert.Equal("running", status.RootElement.GetProperty("state").GetString());

        gate.SetResult();
        await reset.Completion.WaitAsync(Patience);
        using (var status = JsonDocument.Parse(await (await owner.GetAsync("/admin/data/reset/status")).Content.ReadAsStringAsync()))
        {
            Assert.Equal("done", status.RootElement.GetProperty("state").GetString());
            var eventsTables = Kingshot_Utils.Data.Reset.DataGroups.Tables[Kingshot_Utils.Data.Reset.DataGroup.Events].Length; // S2-5 added the schedule's two
            Assert.Equal(eventsTables, status.RootElement.GetProperty("tablesTotal").GetInt32());
            Assert.Equal(eventsTables, status.RootElement.GetProperty("tablesDone").GetInt32());
        }
    }

    [Fact]
    public async Task Factory_reset_needs_its_own_word()
    {
        var recorder = new RecordingFactoryReset();
        using var f = new SiteFactory();
        f.ConfigureTestServices(services => services.AddSingleton<IFactoryReset>(recorder));
        var owner = await AdminSession.SignedInAsync(f);

        foreach (var word in new[] { "", "DELETE", "factory reset", "FACTORY  RESET" })
        {
            var wrong = await owner.PostFormAsync("/admin/data/reset", "/admin/data/reset/factory", new() { ["confirm"] = word });
            Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
        }

        Assert.Empty(recorder.Actors);

        var ok = await owner.PostFormAsync("/admin/data/reset", "/admin/data/reset/factory", new() { ["confirm"] = "FACTORY RESET" });
        Assert.Equal(HttpStatusCode.Redirect, ok.StatusCode);
        Assert.Equal("/admin/data/reset?done=factory", ok.Headers.Location!.OriginalString);
        Assert.Single(recorder.Actors);
    }

    [Fact]
    public async Task Factory_reset_is_refused_while_a_wipe_runs()
    {
        var recorder = new RecordingFactoryReset();
        using var f = new SiteFactory();
        f.ConfigureTestServices(services => services.AddSingleton<IFactoryReset>(recorder));
        var reset = f.Services.GetRequiredService<DataReset>();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        reset.BeforeTable = (_, ct) => gate.Task.WaitAsync(ct);
        Assert.True(await reset.TryStartAsync([DataGroup.Events], "owner"));
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/data/reset", "/admin/data/reset/factory", new() { ["confirm"] = "FACTORY RESET" });

        Assert.Equal("/admin/data/reset?done=already", res.Headers.Location!.OriginalString);
        Assert.Empty(recorder.Actors);
        gate.SetResult();
        await reset.Completion.WaitAsync(Patience);
    }

    [Fact]
    public async Task Factory_reset_is_refused_without_an_initial_owner_password()
    {
        // Signed in through a stored hash: once the reset drops it, nobody could sign in as the owner again.
        var recorder = new RecordingFactoryReset();
        using var f = new SiteFactory().WithConfig("Admin:InitialPassword", null);
        f.ConfigureTestServices(services => services.AddSingleton<IFactoryReset>(recorder));
        await f
            .Services.GetRequiredService<IMySqlDb>()
            .ExecuteAsync(
                "INSERT INTO admin_credentials (id, password_hash, updated_utc) VALUES (1, @hash, UTC_TIMESTAMP(6))",
                new { hash = new Microsoft.AspNetCore.Identity.PasswordHasher<object>().HashPassword(null!, AdminSession.OwnerPassword) }
            );
        var owner = await AdminSession.SignedInAsync(f);

        var res = await owner.PostFormAsync("/admin/data/reset", "/admin/data/reset/factory", new() { ["confirm"] = "FACTORY RESET" });

        Assert.Equal("/admin/data/reset?done=nopassword", res.Headers.Location!.OriginalString);
        Assert.Empty(recorder.Actors);
    }

    [Fact]
    public async Task The_page_renders_in_arabic()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        owner.SetCookie(".AspNetCore.Culture", "c=ar|uic=ar");

        var res = await owner.GetAsync("/admin/data/reset");
        var html = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("البدء من الصفر", html);
        Assert.Contains("مسح البيانات المحددة", html);
        Assert.Contains("إعادة ضبط الموقع بالكامل", html);
        Assert.DoesNotContain("Admin.Reset.", html); // no resource key shown for lack of a translation
    }
}
