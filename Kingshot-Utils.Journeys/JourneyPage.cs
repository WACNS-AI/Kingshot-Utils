using Microsoft.Playwright;

namespace Kingshot_Utils.Journeys;

/// <summary>
/// One visitor in one browser context, at one width and language. It records what a visitor would be shown wrong: console
/// errors, uncaught page errors, responses that failed with a 500 or above, horizontal scrolling and the wrong text direction.
/// <see cref="AssertCleanAsync"/> fails with every recorded problem, so a journey ends by checking all the pages it visited.
/// </summary>
public sealed class JourneyPage
{
    public const int PhoneWidth = 390;

    /// <summary>A tablet held sideways: the narrowest width with the top navigation in the header.</summary>
    public const int TabletWidth = 1024;
    public const int DesktopWidth = 1280;

    /// <summary>The culture cookie the site reads (what the language switcher sets); the value is URL-encoded as a browser sends it.</summary>
    private const string CultureCookie = ".AspNetCore.Culture";

    private readonly IBrowserContext _context;
    private readonly List<string> _problems = [];
    private readonly int _width;
    private readonly int _height;

    /// <summary>The width this visit runs at (<see cref="PhoneWidth"/>, <see cref="TabletWidth"/> or <see cref="DesktopWidth"/>).</summary>
    public int Width => _width;

    /// <summary>The height of the viewport this visit runs at.</summary>
    public int Height => _height;
    private string? _checkedUrl;

    private JourneyPage(IBrowserContext context, IPage page, string baseUrl, int width, int height, string language)
    {
        _height = height;
        _context = context;
        Page = page;
        BaseUrl = baseUrl;
        _width = width;
        Language = language;
    }

    public IPage Page { get; }

    public string BaseUrl { get; }

    /// <summary>The language this visit is in (<c>en</c> or <c>ar</c>); changes when the visitor switches language.</summary>
    public string Language { get; private set; }

    /// <summary>
    /// Runs one journey in its own context and page. A failing journey keeps a trace and a screenshot under
    /// <c>TestResults/journey-traces</c> for CI to upload; a passing one keeps nothing.
    /// </summary>
    public static async Task RunAsync(
        Browser browser,
        string baseUrl,
        int width,
        string language,
        string journeyName,
        Func<JourneyPage, Task> journey
    )
    {
        var page = await OpenAsync(browser, baseUrl, width, language);
        try
        {
            await journey(page);
            await page._context.Tracing.StopAsync();
        }
        catch
        {
            await page.SaveFailureAsync(journeyName);
            throw;
        }
        finally
        {
            await page._context.CloseAsync();
        }
    }

    /// <summary>Opens a page in a fresh context of the given width, with the culture cookie that sets the language.</summary>
    public static async Task<JourneyPage> OpenAsync(Browser browser, string baseUrl, int width, string language)
    {
        var height = width switch
        {
            PhoneWidth => 844,
            TabletWidth => 768,
            _ => 800,
        };
        var context = await browser.Instance.NewContextAsync(
            new BrowserNewContextOptions
            {
                ViewportSize = new ViewportSize { Width = width, Height = height },
            }
        );
        var culture = language == "ar" ? "c%3Dar%7Cuic%3Dar" : "c%3Den%7Cuic%3Den";
        await context.AddCookiesAsync([
            new Cookie
            {
                Name = CultureCookie,
                Value = culture,
                Url = baseUrl,
            },
        ]);
        // DOM snapshots only: the trace viewer still shows the page at every action, and a failure saves a full-page screenshot
        // (SaveFailureAsync). The screencast (Screenshots = true) encoded frames all through every journey, passing or not, and
        // cost about a tenth of the journeys' time in CI with three classes running at once.
        await context.Tracing.StartAsync(new TracingStartOptions { Snapshots = true });

        var page = await context.NewPageAsync();
        var journeyPage = new JourneyPage(context, page, baseUrl, width, height, language);
        journeyPage.Watch(page);
        return journeyPage;
    }

    /// <summary>Text in the language of this visit, so one journey can check both languages.</summary>
    public string Pick(string english, string arabic) => Language == "ar" ? arabic : english;

    /// <summary>
    /// The password box of the owner sign-in and claim pages, found by its field name: its label carries the "Required" mark, so a
    /// label match with an exact name would not find it.
    /// </summary>
    public ILocator PasswordField => Page.Locator("input[name=password]");

    /// <summary>Opens <paramref name="path"/> (a path on the site) and checks the page.</summary>
    public async Task GotoAsync(string path)
    {
        await Page.GotoAsync(BaseUrl + path, new PageGotoOptions { WaitUntil = WaitUntilState.Load });
        await CheckPageAsync();
    }

    /// <summary>
    /// Opens a page of the main menu the way a visitor does. A tab with one page is a link and is clicked. A tab with several pages
    /// opens a popover from 1024px (its <paramref name="itemKey"/> link is clicked); on a phone the tab opens its first page and the
    /// strip of the tab's pages under the header holds the others (the link to <paramref name="href"/> is clicked there).
    /// Tabs are found by their <c>data-tab</c> attribute, so the same call works at both widths.
    /// </summary>
    public async Task OpenTabAsync(string tabId, string itemKey, string? href = null)
    {
        var tab = VisibleIn($"[data-tab='{tabId}']");
        var isButton = await tab.EvaluateAsync<bool>("element => element.tagName === 'BUTTON'");
        await tab.ClickAsync();
        if (isButton)
            await VisibleIn($"a[data-nav='{itemKey}']").ClickAsync();
        else if (href is not null && !Page.Url.EndsWith(href, StringComparison.Ordinal))
            await VisibleIn($".k-subnav a[href='{href}']").ClickAsync();

        await Assertions.Expect(VisibleIn($"[data-tab='{tabId}']")).ToHaveAttributeAsync("aria-current", "page");
        await CheckPageAsync();
    }

    /// <summary>
    /// Changes the language with the site's own language button in the header: it opens a list of languages in their own names and
    /// the chosen one is a form button. Waits for the page in the new language, then checks it.
    /// </summary>
    public async Task SwitchLanguageAsync(string language)
    {
        await VisibleIn("button.k-langbtn[popovertarget]").ClickAsync();
        await Page.Locator($"#lang-pop button[name='culture'][value='{language}']").ClickAsync();
        await Page.WaitForFunctionAsync($"() => document.documentElement.lang === '{language}'");
        Language = language;
        await CheckPageAsync();
    }

    /// <summary>
    /// Fails with every problem recorded in this run: console errors, uncaught page errors, 500-and-above responses, and
    /// on each page visited, horizontal scrolling and the wrong <c>dir</c> for the language.
    /// </summary>
    public async Task AssertCleanAsync()
    {
        if (Page.Url != _checkedUrl)
            await CheckPageAsync();
        // Every problem is printed, so a failure names the page and the message, not just a count.
        Assert.True(_problems.Count == 0, "Recorded problems:\n" + string.Join("\n", _problems));
    }

    /// <summary>
    /// Checks the page that is showing now: its text direction and whether it scrolls sideways at this width. Call it after
    /// every navigation; the problems stay recorded until <see cref="AssertCleanAsync"/>.
    /// </summary>
    public async Task CheckPageAsync()
    {
        await WaitForLoadAsync();
        var url = Page.Url;
        _checkedUrl = url;

        var dir = await Page.EvaluateAsync<string>("document.documentElement.dir");
        var expected = Language == "ar" ? "rtl" : "ltr";
        if (dir != expected)
            Record($"wrong text direction on {url}: html dir is '{dir}', expected '{expected}' for {Language}");

        var scrollWidth = await Page.EvaluateAsync<int>("document.documentElement.scrollWidth");
        var clientWidth = await Page.EvaluateAsync<int>("document.documentElement.clientWidth");
        // One pixel of rounding is not sideways scrolling: a fraction of a pixel can make the two differ by one.
        if (scrollWidth > clientWidth + 1)
        {
            Record(
                $"horizontal scroll on {url} at {_width}px: scrollWidth {scrollWidth} is wider than clientWidth {clientWidth} ({await WideElementsAsync()})"
            );
        }
    }

    /// <summary>
    /// Waits until the page showing now has loaded (its load event, which also waits for its frames). Asked of the page itself,
    /// not with <c>WaitForLoadStateAsync</c>: the .NET client answers that from a list of load events it keeps on its own reader
    /// thread, checks the list and only then starts listening, so a load that lands between the two is missed and the wait runs
    /// to its timeout on a page that loaded long ago. That happens after a click that navigates (the language switch, a menu
    /// link), where the test reaches this wait just as the new page loads. The page's own readyState cannot be missed.
    /// The check is written as a function: a bare expression is run with eval in the page, which the site's CSP forbids.
    /// </summary>
    private Task WaitForLoadAsync() => Page.WaitForFunctionAsync("() => document.readyState === 'complete'");

    /// <summary>The first elements whose right edge passes the window and none of whose children do (the deepest culprits), named by tag, classes and edge, so a sideways-scroll failure points at its cause.</summary>
    public Task<string> WideElementsAsync() =>
        Page.EvaluateAsync<string>(
            "() => [...document.body.querySelectorAll('*')].filter(e => e.getBoundingClientRect().right > document.documentElement.clientWidth + 1 && e.getBoundingClientRect().width > 0 && (![...e.children].some(c => c.getBoundingClientRect().right > document.documentElement.clientWidth + 1) || !e.parentElement.getBoundingClientRect() || e.parentElement.getBoundingClientRect().right <= document.documentElement.clientWidth + 1))"
                + ".slice(0, 6).map(e => e.tagName.toLowerCase() + (e.className && e.className.baseVal === undefined ? '.' + String(e.className).trim().split(' ').join('.') : '') + ' left=' + Math.round(e.getBoundingClientRect().left) + ' right=' + Math.round(e.getBoundingClientRect().right)).join('; ')"
        );

    /// <summary>The first element matching <paramref name="selector"/> that is shown; the phone and desktop menus both exist in the page.</summary>
    private ILocator VisibleIn(string selector) => Page.Locator(selector).Filter(new LocatorFilterOptions { Visible = true }).First;

    private void Watch(IPage page)
    {
        page.Console += (_, message) =>
        {
            // A page that answers with its own error status (the 404 page, a set-password link that is not valid) makes Chromium log
            // the document's status as a console error; that is the page working. A failed sub-resource is still recorded.
            if (message.Type == "error" && !(message.Text.StartsWith("Failed to load resource", StringComparison.Ordinal) && (message.Location == page.Url || message.Location.StartsWith(page.Url + ":", StringComparison.Ordinal))))
                Record($"console error on {page.Url}: {message.Text} (from {message.Location})");
        };
        page.PageError += (_, error) => Record($"uncaught page error on {page.Url}: {error}");
        page.Response += (_, response) =>
        {
            if (response.Status >= 500)
                Record($"HTTP {response.Status} for {response.Url}");
        };
    }

    private void Record(string problem)
    {
        if (!_problems.Contains(problem))
            _problems.Add(problem);
    }

    /// <summary>
    /// The folder with the solution file. A test run's current folder is its output folder, so the traces would land somewhere
    /// CI does not look; the solution folder is where CI uploads <c>TestResults</c> from.
    /// </summary>
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
                return dir.FullName;
        }
        return Directory.GetCurrentDirectory();
    }

    private async Task SaveFailureAsync(string journeyName)
    {
        // Best effort: a failed diagnostic must not hide the journey's own failure.
        try
        {
            var folder = Path.Combine(RepositoryRoot(), "TestResults", "journey-traces");
            Directory.CreateDirectory(folder);
            var name = $"{journeyName}-{_width}-{Language}";
            await Page.ScreenshotAsync(new PageScreenshotOptions { Path = Path.Combine(folder, name + ".png"), FullPage = true });
            await _context.Tracing.StopAsync(new TracingStopOptions { Path = Path.Combine(folder, name + ".zip") });
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Could not save the trace for {journeyName}: {ex.Message}");
        }
    }
}
