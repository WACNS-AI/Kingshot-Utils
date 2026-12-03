using Microsoft.Playwright;

namespace Kingshot_Utils.Journeys;

/// <summary>One headless Chromium for the whole run; each journey opens its own browser context in it.</summary>
public sealed class Browser : IAsyncLifetime
{
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public IBrowser Instance => _browser ?? throw new InvalidOperationException("The browser has not started.");

    public async Task InitializeAsync()
    {
        if (!BrowserInstall.IsInstalled())
            throw new InvalidOperationException(BrowserInstall.MissingMessage);

        _playwright = await Playwright.CreateAsync();
        try
        {
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions { Headless = true });
        }
        catch
        {
            _playwright.Dispose();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        if (_browser is not null)
            await _browser.CloseAsync();
        _playwright?.Dispose();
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
