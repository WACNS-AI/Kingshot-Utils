using Kingshot_Utils.Tests.Admin;
using static Kingshot_Utils.Tests.ViewAs.ViewAsHarness;

namespace Kingshot_Utils.Tests.ViewAs;

/// <summary>Everything a view does is in the audit log under the owner, never the user, and never with a secret.</summary>
public class ViewAsAuditTests
{
    [Fact]
    public async Task Start_pages_blocked_requests_and_stop_are_written_under_the_owner()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target);
        await owner.GetAsync("/account?secret=1");
        await owner.PostFormAsync("/account", "/account/player", new() { ["clear"] = "true" }); // refused: read-only
        await owner.GetAsync("/admin/users"); // refused: never available
        await owner.PostFormAsync("/account", "/view-as/stop");

        var rows = await AuditRowsAsync(f);
        var actions = rows.Select(r => r.Action).ToList();
        Assert.Equal("viewas.start", actions[0]);
        Assert.Equal("viewas.stop", actions[^1]);
        Assert.Contains("viewas.page", actions);
        Assert.Equal(["forbidden", "readonly"], rows.Where(r => r.Action == "viewas.blocked").Select(r => r.Outcome).Order().ToList());

        foreach (var row in rows)
        {
            Assert.Equal(owner.UserId, row.ActorUserId); // the owner, never the user
            Assert.Equal($"user={target}", row.Target);
            Assert.Contains("owner", row.ActorName!);
            Assert.Contains("mode=readonly session=", row.Details!);
        }

        var session = rows[0].Details![(rows[0].Details!.IndexOf("session=", StringComparison.Ordinal) + 8)..];
        Assert.Equal(32, session.Length);
        Assert.All(rows, r => Assert.Contains(session, r.Details!));

        var all = string.Join('\n', rows.Select(r => $"{r.Details} {r.Target} {r.ActorName} {r.Outcome}"));
        Assert.DoesNotContain("secret=1", all); // no query strings
        Assert.DoesNotContain(AdminSession.OwnerPassword, all);
        Assert.Contains("GET /account", all);
        Assert.Contains("POST /account/player", all);
    }

    [Fact]
    public async Task The_start_form_is_audited_with_the_password_masked_and_a_wrong_password_is_recorded()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        var wrong = WrongPassword();
        await StartAsync(owner, target, password: wrong);
        await StartOkAsync(owner, target);

        var rows = await AuditRowsAsync(f, "");
        var all = string.Join('\n', rows.Select(r => $"{r.Action} {r.Details} {r.Outcome}"));
        Assert.DoesNotContain(AdminSession.OwnerPassword, all);
        Assert.DoesNotContain(wrong, all);
        Assert.Contains(rows, r => r.Action == "viewas.start" && r.Outcome == "wrong-password");
        Assert.Contains(rows, r => r.Action == "viewas.start" && r.Outcome == "ok");
        Assert.Contains(rows, r => r.Action == "admin.users.start-view-as" && r.Details!.Contains("password=***"));
    }

    [Fact]
    public async Task Writes_in_full_access_are_tagged_as_the_owner()
    {
        using var f = NewFactory();
        await SaveSettingsAsync(f, s => s with { ViewAsFullAccessEnabled = true });
        var target = await AddUserAsync(f, "target", UserName);
        var owner = await OwnerAsync(f);
        await StartOkAsync(owner, target, "full");
        await owner.PostFormAsync("/account", "/account/player", new() { ["clear"] = "true" });

        var rows = await AuditRowsAsync(f, "");
        var write = Assert.Single(rows, r => r.Action == "viewas.write");
        Assert.Contains("as owner " + owner.UserId, write.Details!);
        Assert.Contains($"viewing {target}", write.Details!);
        Assert.Contains("POST /account/player", write.Details!);

        // The action's own [Audit] row names the owner as the actor, not the user whose account it changed.
        var action = Assert.Single(rows, r => r.Action == "account.player");
        Assert.Equal(owner.UserId, action.ActorUserId);
        Assert.StartsWith($"as owner {owner.UserId} viewing {target}", action.Details);
    }

    [Fact]
    public async Task The_break_glass_owner_is_recorded_without_an_account_id()
    {
        using var f = NewFactory();
        var target = await AddUserAsync(f, "target", UserName);
        var admin = await AdminSession.SignedInAsync(f);
        await admin.PostFormAsync("/admin/users", $"/admin/users/{target}/view-as", new() { ["password"] = AdminSession.OwnerPassword, ["mode"] = "readonly" });
        await admin.GetAsync("/");

        var rows = await AuditRowsAsync(f);
        Assert.NotEmpty(rows);
        Assert.All(rows, r => Assert.Null(r.ActorUserId));
        Assert.All(rows, r => Assert.Equal(r.Action == "viewas.start" ? "owner (password)" : "owner (viewing as Plain Pavel)", r.ActorName));
    }
}
