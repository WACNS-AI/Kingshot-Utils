namespace Kingshot_Utils.Journeys;

/// <summary>
/// A journey that runs in a real browser at each width and language (see <see cref="JourneyLayouts"/>). Without an installed
/// Chromium it is skipped on a PC, so a developer without the browser still gets a green run; in CI (<c>CI=true</c>) it runs
/// and fails, so a missing install step cannot pass unnoticed.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class JourneyTheoryAttribute : TheoryAttribute
{
    public JourneyTheoryAttribute()
    {
        if (!BrowserInstall.IsCi && !BrowserInstall.IsInstalled())
            Skip = BrowserInstall.MissingMessage;
    }
}

/// <summary>The four layouts every journey runs in: a phone and a desktop width, each in English and Arabic.</summary>
public static class JourneyLayouts
{
    public static TheoryData<int, string> All =>
        new()
        {
            { JourneyPage.PhoneWidth, "en" },
            { JourneyPage.PhoneWidth, "ar" },
            { JourneyPage.DesktopWidth, "en" },
            { JourneyPage.DesktopWidth, "ar" },
        };
}
