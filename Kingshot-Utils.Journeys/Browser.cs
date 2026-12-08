using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Playwright;

namespace Kingshot_Utils.Journeys;

/// <summary>
/// The headless Chromium of the whole run, handed to each journey class; each journey opens its own browser context in it, so
/// journeys of classes running side by side share no cookies, storage or pages. It starts when the first class asks for it and
/// closes when the run ends (<see cref="TestRunCleanup"/>).
/// </summary>
public sealed class Browser : IAsyncLifetime
{
    private static readonly SemaphoreSlim StartGate = new(1, 1);
    private static IPlaywright? _playwright;
    private static IBrowser? _shared;

    private IBrowser? _browser;

    public IBrowser Instance => _browser ?? throw new InvalidOperationException("The browser has not started.");

    public async Task InitializeAsync() => _browser = await SharedAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    private static async Task<IBrowser> SharedAsync()
    {
        await StartGate.WaitAsync();
        try
        {
            if (_shared is not null)
                return _shared;
            if (!BrowserInstall.IsInstalled())
                throw new InvalidOperationException(BrowserInstall.MissingMessage);

            var playwright = await Playwright.CreateAsync();
            try
            {
                _shared = await playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
            }
            catch
            {
                playwright.Dispose();
                throw;
            }

            _playwright = playwright;
            TestRunCleanup.Register(CloseAsync);
            return _shared;
        }
        finally
        {
            StartGate.Release();
        }
    }

    private static async Task CloseAsync()
    {
        if (_shared is not null)
            await _shared.CloseAsync();
        _playwright?.Dispose();
        _shared = null;
        _playwright = null;
    }
}

/// <summary>Whether Playwright's Chromium is on this machine, read from the folder Playwright installs it into.</summary>
internal static class BrowserInstall
{
    public const string MissingMessage = "Chromium is not installed; run the Playwright install step";

    public static bool IsCi => string.Equals(Environment.GetEnvironmentVariable("CI"), "true", StringComparison.OrdinalIgnoreCase);

    /// <summary>Headless runs use the headless shell, which the install step puts next to the full Chromium.</summary>
    public static bool IsInstalled()
    {
        var root = BrowsersPath();
        return Directory.Exists(root)
            && Directory.EnumerateDirectories(root).Any(d => Path.GetFileName(d).StartsWith("chromium_headless_shell-", StringComparison.Ordinal));
    }

    private static string BrowsersPath()
    {
        var configured = Environment.GetEnvironmentVariable("PLAYWRIGHT_BROWSERS_PATH");
        if (!string.IsNullOrWhiteSpace(configured))
            return configured;
        if (OperatingSystem.IsWindows())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ms-playwright");
        if (OperatingSystem.IsMacOS())
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Caches", "ms-playwright");
        var cache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (string.IsNullOrWhiteSpace(cache))
            cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cache");
        return Path.Combine(cache, "ms-playwright");
    }
}
