using System.Net;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Data;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;

namespace Kingshot_Utils.Tests.Admin;

public class AdminBackupTests
{
    [Fact]
    public async Task Backup_leaves_no_temp_file_behind()
    {
        using var scratch = new ScratchFolder();
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        f.Services.GetRequiredService<BackupGate>().TempDirectory = scratch.Dir;

        using var res = await owner.GetAsync("/admin/backup");
        var sql = await res.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains("CREATE TABLE", sql);
        await Eventually(() => scratch.DumpFiles == 0);
    }

    [Fact]
    public async Task The_dump_is_on_disk_while_it_streams_and_the_gate_covers_the_download()
    {
        using var scratch = new ScratchFolder();
        using var f = new SiteFactory();
        var owner = await AdminSession.SignedInAsync(f);
        var gate = f.Services.GetRequiredService<BackupGate>();
        gate.TempDirectory = scratch.Dir;

        // Headers only: the body is not read, so the download is still in progress.
        using var first = await owner.GetAsync("/admin/backup", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(1, scratch.DumpFiles);

        using var second = await owner.GetAsync("/admin/backup");
        Assert.Equal(HttpStatusCode.Redirect, second.StatusCode);
        Assert.Contains("done=backup-busy", second.Headers.Location!.ToString());

        var sql = await first.Content.ReadAsStringAsync();
        Assert.Contains("CREATE TABLE", sql);

        await Eventually(() => GateFree(gate));
        await Eventually(() => scratch.DumpFiles == 0);
        using var third = await owner.GetAsync("/admin/backup");
        Assert.Equal(HttpStatusCode.OK, third.StatusCode);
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
        using var scratch = new ScratchFolder();
        using var f = new SiteFactory().ConfigureTestServices(s =>
            s.AddSingleton<IMySqlDb>(sp => new FaultyMySqlDb(new MySqlDb(sp.GetRequiredService<DbOptions>()), _ => false))
        );
        var owner = await AdminSession.SignedInAsync(f);
        var gate = f.Services.GetRequiredService<BackupGate>();
        gate.TempDirectory = scratch.Dir;
        ((FaultyMySqlDb)f.Services.GetRequiredService<IMySqlDb>()).FailOpen = true;

        using var res = await owner.GetAsync("/admin/backup");

        Assert.Equal(HttpStatusCode.InternalServerError, res.StatusCode);
        Assert.True(GateFree(gate));
        Assert.Equal(0, scratch.DumpFiles);
    }

    [Fact]
    public async Task A_cancelled_export_stops_and_frees_the_gate()
    {
        using var scratch = new ScratchFolder();
        var export = new SlowExport();
        using var f = new SiteFactory().ConfigureTestServices(s => s.AddSingleton<IBackupExport>(export));
        var owner = await AdminSession.SignedInAsync(f);
        var gate = f.Services.GetRequiredService<BackupGate>();
        gate.TempDirectory = scratch.Dir;

        using var cts = new CancellationTokenSource();
        var pending = owner.GetAsync("/admin/backup", HttpCompletionOption.ResponseHeadersRead, cts.Token);
        await export.Started.Task.WaitAsync(TimeSpan.FromSeconds(30));
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        await Eventually(() => GateFree(gate));
        Assert.Equal(0, scratch.DumpFiles);
    }

    /// <summary>Writes slowly until the request is cancelled. Fails the test (rather than hanging) if it never is.</summary>
    private sealed class SlowExport : IBackupExport
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task RunAsync(MySqlConnection conn, Stream destination, CancellationToken ct)
        {
            Started.TrySetResult();
            var chunk = new byte[4096];
            for (var i = 0; i < 400; i++)
            {
                await destination.WriteAsync(chunk, ct);
                await Task.Delay(10, ct);
            }

            throw new InvalidOperationException("the export was never cancelled");
        }
    }

    /// <summary>A folder of the test's own, so only this test's dump files are counted.</summary>
    private sealed class ScratchFolder : IDisposable
    {
        public ScratchFolder()
        {
            Dir = Path.Combine(Path.GetTempPath(), "kingshot-backup-tests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Dir);
        }

        public string Dir { get; }

        public int DumpFiles => Directory.GetFiles(Dir, "kingshot-backup-*.sql").Length;

        public void Dispose() => Directory.Delete(Dir, recursive: true);
    }

    private static bool GateFree(BackupGate gate)
    {
        if (!gate.TryEnter())
            return false;
        gate.Exit();
        return true;
    }

    /// <summary>The server releases the gate and deletes the file just after the client has read the last byte.</summary>
    private static async Task Eventually(Func<bool> condition)
    {
        for (var i = 0; i < 400 && !condition(); i++)
            await Task.Delay(25);
        Assert.True(condition());
    }
}
