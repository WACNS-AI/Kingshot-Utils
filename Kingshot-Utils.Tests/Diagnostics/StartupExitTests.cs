using System.Diagnostics;
using Kingshot_Utils.Diagnostics;

namespace Kingshot_Utils.Tests.Diagnostics;

public class StartupExitTests
{
    [Fact]
    public async Task A_failed_start_is_rethrown_after_it_is_logged()
    {
        var boom = new InvalidOperationException("boom");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => StartupGuard.RunAsync(() => throw boom, null));

        Assert.Same(boom, thrown);
    }

    [Fact]
    public async Task A_good_start_runs_the_work_once()
    {
        var runs = 0;

        await StartupGuard.RunAsync(() => Task.FromResult(++runs), null);

        Assert.Equal(1, runs);
    }

    /// <summary>
    /// The real process, pointed at a database that refuses connections: it must end with exit code 1 (so Docker's restart
    /// policy fires), not stay alive. The 2026-12-14 incident was exactly this: MySQL came up after the app, start-up threw,
    /// and the container stayed "Up" with no web server listening.
    /// </summary>
    [Fact]
    public async Task The_site_exits_with_code_1_when_the_database_never_answers()
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "Kingshot-Utils.dll");
        var start = new ProcessStartInfo("dotnet", $"\"{dll}\"")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["ConnectionStrings__Default"] = "Server=127.0.0.1;Port=1;Database=x;User ID=u;Password=p;Connection Timeout=2";
        start.Environment["Admin__InitialPassword"] = "Str0ng-Test-Passw0rd-xyz!";
        start.Environment["Secrets__MasterKey"] = Convert.ToBase64String(new byte[32]);
        start.Environment["Database__StartupWaitSeconds"] = "2";
        start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Production";

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        try
        {
            await process.WaitForExitAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("The site was still running 90 s after a failed start. Output: " + await output);
        }

        Assert.Equal(1, process.ExitCode);
        Assert.Contains("giving up", await output + await errors);
    }
}
