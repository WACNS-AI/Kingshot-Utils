using Kingshot_Utils.Jobs;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Jobs;

public class JobLoopTests
{
    private static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    private static async Task SurvivesFailureAsync(Exception failure)
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var cts = new CancellationTokenSource();
        var calls = 0;
        var loop = JobLoop.RunAsync(
            "test",
            Tick,
            clock,
            null,
            _ =>
            {
                if (Interlocked.Increment(ref calls) == 1)
                    throw failure;
                return Task.CompletedTask;
            },
            cts.Token
        );

        // A tick advanced before the loop has armed its next delay is lost, so the clock is advanced again until the call is seen.
        for (var i = 1; i <= 2; i++)
        {
            for (var spin = 0; spin < 500 && Volatile.Read(ref calls) < i; spin++)
            {
                clock.Advance(Tick);
                await Task.Delay(10);
            }
        }

        Assert.True(Volatile.Read(ref calls) >= 2);
        Assert.False(loop.IsCompleted);
        cts.Cancel();
        await loop;
    }

    [Fact]
    public Task A_timeout_style_cancellation_does_not_end_the_loop() => SurvivesFailureAsync(new TaskCanceledException());

    [Fact]
    public Task Any_other_exception_does_not_end_the_loop() => SurvivesFailureAsync(new InvalidOperationException("boom"));

    [Fact]
    public async Task Shutdown_ends_the_loop_without_throwing()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        using var cts = new CancellationTokenSource();
        var loop = JobLoop.RunAsync("test", Tick, clock, null, _ => Task.CompletedTask, cts.Token);
        cts.Cancel();
        await loop;
        Assert.True(loop.IsCompletedSuccessfully);
    }

    [Fact]
    public void Host_ignores_background_service_failures()
    {
        using var f = new SiteFactory();
        Assert.Equal(
            BackgroundServiceExceptionBehavior.Ignore,
            f.Services.GetRequiredService<IOptions<HostOptions>>().Value.BackgroundServiceExceptionBehavior
        );
    }
}
