using Kingshot_Utils.Paging;
using System.Net;
using Kingshot_Utils.Audit;
using Kingshot_Utils.Data;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class AuditLogTests
{
    private static Task<IReadOnlyList<AuditEntry>> Rows(SiteFactory f, string action) =>
        f.Services.GetRequiredService<AuditLog>().SearchAsync(new AuditQuery(Action: action), KeysetRequest.FirstPage(50)).ContinueWith(t => t.Result.Rows);

    [Fact]
    public async Task Admin_post_is_recorded_with_actor_outcome_and_form()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);

        var res = await admin.PostFormAsync("/admin/controls", "/admin/cached-only", new() { ["enabled"] = "true" });
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);

        var row = Assert.Single(await Rows(f, "admin.cached-only"));
        Assert.Equal("done:cached-on", row.Outcome);
        Assert.Equal("owner (password)", row.ActorName);
        Assert.True(row.ActorAdminCookie);
        Assert.Contains("enabled=true", row.Details);
        Assert.DoesNotContain("RequestVerificationToken", row.Details);
    }

    [Fact]
    public async Task Admin_login_records_failures_with_the_password_masked_and_success()
    {
        using var f = new SiteFactory();
        var s = new AdminSession(f);
        await s.LoginAsync("wrong-guess");
        await s.LoginAsync(AdminSession.OwnerPassword);

        var rows = await Rows(f, "auth.admin.login");
        Assert.Equal(2, rows.Count);
        Assert.Equal("ok", rows[0].Outcome); // newest first
        Assert.Equal("wrong-password", rows[1].Outcome);
        Assert.All(rows, r => Assert.Contains("password=***", r.Details));
        Assert.DoesNotContain(rows, r => r.Details!.Contains("wrong-guess") || r.Details.Contains(AdminSession.OwnerPassword));
    }

    [Fact]
    public async Task Page_reads_are_not_recorded()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        await admin.GetAsync("/admin");
        await admin.GetAsync("/admin/users");
        Assert.Empty(await Rows(f, "admin."));
    }

    [Fact]
    public async Task Audit_page_is_owner_only_lists_rows_and_filters_by_action()
    {
        using var f = new SiteFactory();
        Assert.NotEqual(HttpStatusCode.OK, (await new AdminSession(f).GetAsync("/admin/audit")).StatusCode);

        var admin = await AdminSession.SignedInAsync(f);
        await admin.PostFormAsync("/admin/controls", "/admin/cache/clear", new());

        var all = await (await admin.GetAsync("/admin/audit")).Content.ReadAsStringAsync();
        Assert.Contains("data-audit-action=\"admin.clear-cache\"", all);
        Assert.Contains("data-audit-action=\"auth.admin.login\"", all);

        var filtered = await (await admin.GetAsync("/admin/audit?action=admin.")).Content.ReadAsStringAsync();
        Assert.Contains("data-audit-action=\"admin.clear-cache\"", filtered);
        Assert.DoesNotContain("data-audit-action=\"auth.admin.login\"", filtered);
    }

    [Fact]
    public async Task Retention_is_configurable_including_forever()
    {
        using var f = new SiteFactory();
        var admin = await AdminSession.SignedInAsync(f);
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        Assert.Equal(0, (await settings.GetAsync()).AuditLogRetentionDays); // forever by default

        var bad = await admin.PostFormAsync("/admin/audit", "/admin/audit/settings", new() { ["retentionDays"] = "-1" });
        Assert.Contains("error=range", bad.Headers.Location!.OriginalString);

        var ok = await admin.PostFormAsync("/admin/audit", "/admin/audit/settings", new() { ["retentionDays"] = "90" });
        Assert.Contains("done=saved", ok.Headers.Location!.OriginalString);
        Assert.Equal(90, (await settings.GetAsync()).AuditLogRetentionDays);
    }

    [Fact]
    public async Task Rows_past_retention_are_pruned_and_forever_keeps_them()
    {
        using var f = new SiteFactory();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var settings = f.Services.GetRequiredService<ISiteSettingsService>();
        await db.ExecuteAsync("INSERT INTO audit_log (utc, action) VALUES (@old, 'test.old')", new { old = DateTime.UtcNow.AddDays(-400) });

        var log = f.Services.GetRequiredService<AuditLog>();
        await log.WriteAsync(null, "test.new");
        Assert.Single(await Rows(f, "test.old")); // 0 = forever

        await settings.SaveAsync((await settings.GetAsync()) with { AuditLogRetentionDays = 30 });
        var fresh = new AuditLog(db, settings, TimeProvider.System); // a new instance prunes on its first write
        await fresh.WriteAsync(null, "test.new");
        Assert.Empty(await Rows(f, "test.old"));
        Assert.Equal(2, (await Rows(f, "test.new")).Count);
    }
}
