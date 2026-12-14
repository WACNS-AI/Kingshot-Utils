namespace Kingshot_Utils.Diagnostics;

/// <summary>
/// Makes a failed start-up end the process with a non-zero exit code. Left alone, an unhandled exception in a container's
/// PID 1 can leave the process alive but dead (the runtime ends it with SIGABRT, which Linux ignores for PID 1 without a
/// handler), so Docker's restart policy never fires and the site stays down. <see cref="Environment.Exit(int)"/> ends it for real.
/// </summary>
public static class StartupGuard
{
    public const int FailedExitCode = 1;

    private static int _registered;

    /// <summary>
    /// Runs the start-up work; on any exception logs it as critical and rethrows, so nothing swallows it and, in the real
    /// process, <see cref="ExitOnUnhandled"/> ends it with <see cref="FailedExitCode"/>. (A test host that builds the site
    /// in-process still sees the exception, as before.)
    /// </summary>
    public static async Task RunAsync(Func<Task> startup, ILogger? logger)
    {
        try
        {
            await startup();
        }
        catch (Exception ex)
        {
            logger?.LogCritical(
                ex,
                "Start-up failed; the process will exit with code {Code} so the host restarts the site",
                FailedExitCode
            );
            throw;
        }
    }

    /// <summary>
    /// Last resort for an exception nothing catches (one thrown out of Program's top-level code, or on a thread): print it
    /// and exit non-zero. Unobserved task exceptions do not come here (the runtime ignores them), and need not.
    /// </summary>
    public static void ExitOnUnhandled()
    {
        if (Interlocked.Exchange(ref _registered, 1) == 1)
            return;
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            Console.Error.WriteLine($"Unhandled exception, exiting: {e.ExceptionObject}");
            Environment.Exit(FailedExitCode);
        };
    }
}
