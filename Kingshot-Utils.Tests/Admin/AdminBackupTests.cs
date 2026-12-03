using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Admin;

public class AdminBackupTests
{
    private static int BackupFilesInTemp() => Directory.GetFiles(Path.GetTempPath(), "kingshot-backup-*.sql").Length;

    [Fact]
    public async Task Backup_leaves_no_temp_file_behind()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var before = BackupFilesInTemp();

        using var res = await owner.GetAsync("/admin/backup");
        var sql = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("CREATE TABLE", sql);
        Assert.Equal(before, BackupFilesInTemp());
    }

    [Fact]
    public async Task A_second_backup_while_one_runs_is_refused()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var gate = f.Services.GetRequiredService<BackupGate>();

        Assert.True(gate.TryEnter());
        try
        {
            using var busy = await owner.GetAsync("/admin/backup");

            Assert.Equal(HttpStatusCode.Redirect, busy.StatusCode);
            Assert.Contains("done=backup-busy", busy.Headers.Location!.ToString());
        }
        finally
        {
            gate.Exit();
        }

        using var ok = await owner.GetAsync("/admin/backup");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task The_controls_page_explains_a_refused_backup()
    {
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);

        var page = await owner.GetAsync("/admin/controls?done=backup-busy");
        var html = await page.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Contains("data-admin-done=\"backup-busy\"", html);
        Assert.Contains("already running", html);
    }

    [Fact]
    public async Task A_failed_export_releases_the_gate_and_the_file()
    {
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddSingleton<IMySqlDb>(sp => new FaultyMySqlDb(new MySqlDb(sp.GetRequiredService<DbOptions>()), _ => false))
        );
        var owner = await AdminSession.SignedInAsync(f);
        var gate = f.Services.GetRequiredService<BackupGate>();
        ((FaultyMySqlDb)f.Services.GetRequiredService<IMySqlDb>()).FailOpen = true;
        var before = BackupFilesInTemp();

        using var res = await owner.GetAsync("/admin/backup");

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.True(gate.TryEnter());
        gate.Exit();
        Assert.Equal(before, BackupFilesInTemp());
    }
}
