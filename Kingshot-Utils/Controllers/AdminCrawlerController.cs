using System.Globalization;
using Kingshot_Utils.Admin;
using Kingshot_Utils.Crawler;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Storage;
using Kingshot_Utils.Search;
using Kingshot_Utils.Settings;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Kingshot_Utils.Controllers;

/// <summary>The crawler and search settings as typed. <see cref="Kingdoms"/> is a list of kingdom ids, comma or space separated.</summary>
public sealed class CrawlerForm
{
    public bool Enabled { get; set; }
    public string? Scope { get; set; }
    public string? Kingdoms { get; set; }
    public int? IntervalHours { get; set; }
    public int? PriorityAfterFetchHours { get; set; }
    public int? PriorityAfterOverdueHours { get; set; }
    public int? MaxCallsPerDay { get; set; }
    public int? MaxCallsPerMinute { get; set; }
    public int? TickSeconds { get; set; }
    public int? AlliancesPerKingdom { get; set; }
    public int? KingdomPageSize { get; set; }
    public int? Parallelism { get; set; }
    public int? VisitorReserve { get; set; }
    public bool TopPlayers { get; set; }
    public bool PlayerDetails { get; set; }
    public bool MembersFull { get; set; }
    public bool Unaffiliated { get; set; }
    public bool AutoScale { get; set; }
    public int? KeySharePercent { get; set; }
    public int? ParallelPerKey { get; set; }
    public bool RefreshStored { get; set; }
    public int? RetryMinutes { get; set; }
    public int? WaitSeconds { get; set; }
    public bool FollowUp { get; set; }
    public int? SearchMinChars { get; set; }
    public int? SearchSuggestResults { get; set; }
    public int? SearchMaxResults { get; set; }
    public int? SearchRebuildWorkers { get; set; }

    /// <summary>Error code → (min, max) for every number on the form: the check in the controller and the field's range and
    /// message on the page read the same limits.</summary>
    public static readonly IReadOnlyDictionary<string, (int Min, int Max)> Ranges = new Dictionary<string, (int, int)>
    {
        ["Interval"] = (1, 720),
        ["PriorityAfterFetch"] = (0, 8760),
        ["PriorityAfterOverdue"] = (0, 8760),
        ["PerDay"] = (0, 1_000_000),
        ["PerMinute"] = (1, 1000),
        ["Tick"] = (5, 3600),
        ["Alliances"] = (0, 100),
        ["PageSize"] = (1, 100),
        ["Parallelism"] = (1, CrawlerJob.MaxParallelism),
        ["Reserve"] = (0, 1_000_000),
        ["Retry"] = (1, 1440),
        ["KeyShare"] = (1, 100),
        ["PerKey"] = (1, CrawlerJob.MaxParallelism),
        ["Wait"] = (0, MightPulseHttpClient.MaxWaitSeconds),
        ["MinChars"] = (1, 20),
        ["SuggestResults"] = (1, 20),
        ["Workers"] = (SearchRebuildJob.MinWorkers, SearchRebuildJob.MaxWorkers),
        ["MaxResults"] = (5, 200),
    };

    public static bool Fits(string code, int? value) => value is { } v && v >= Ranges[code].Min && v <= Ranges[code].Max;

    public static CrawlerForm From(SiteSettings s) =>
        new()
        {
            Enabled = s.CrawlerEnabled,
            Scope = s.CrawlerScope.ToString(),
            Kingdoms = string.Join(", ", s.CrawlerKingdoms),
            IntervalHours = s.CrawlerIntervalHours,
            PriorityAfterFetchHours = s.CrawlerPriorityAfterFetchHours,
            PriorityAfterOverdueHours = s.CrawlerPriorityAfterOverdueHours,
            MaxCallsPerDay = s.CrawlerMaxCallsPerDay,
            MaxCallsPerMinute = s.CrawlerMaxCallsPerMinute,
            TickSeconds = s.CrawlerTickSeconds,
            AlliancesPerKingdom = s.CrawlerAlliancesPerKingdom,
            KingdomPageSize = s.CrawlerKingdomPageSize,
            Parallelism = s.CrawlerParallelism,
            VisitorReserve = s.InteractiveDailyReserve,
            TopPlayers = s.CrawlerTopPlayers,
            PlayerDetails = s.CrawlerPlayerDetails,
            MembersFull = s.CrawlerAllianceMembersFull,
            Unaffiliated = s.CrawlerUnaffiliatedPlayers,
            AutoScale = s.CrawlerAutoScale,
            KeySharePercent = s.CrawlerKeySharePercent,
            ParallelPerKey = s.CrawlerParallelPerKey,
            RefreshStored = s.CrawlerRefreshStored,
            RetryMinutes = s.CrawlerRetryMinutes,
            WaitSeconds = s.CrawlerWaitSeconds,
            FollowUp = s.CrawlerFollowUp,
            SearchMinChars = s.SearchMinChars,
            SearchSuggestResults = s.SearchSuggestResults,
            SearchMaxResults = s.SearchMaxResults,
            SearchRebuildWorkers = s.SearchRebuildWorkers,
        };
}

public sealed record AdminCrawlerPageModel(
    CrawlerForm Form,
    SiteSettings Settings,
    CrawlerStats Stats,
    long IndexedPlayers,
    long IndexedAlliances,
    IReadOnlyList<string> Errors,
    string? Done,
    SearchRebuildStatus Rebuild,
    CrawlerCapacity? Capacity = null
);

/// <summary>Owner-only crawler: its settings (and the search settings), status and controls.</summary>
[Route("admin/crawler")]
[Authorize(Policy = AdminAuth.OwnerPolicy)]
public sealed class AdminCrawlerController(
    CrawlerJob crawler,
    SearchIndex search,
    SearchRebuildJob rebuild,
    ISiteSettingsService settings,
    TimeProvider time,
    MightPulse.Keys.ApiKeyPool? pool = null
) : Controller
{
    private static readonly string[] DoneCodes = ["saved", "run", "reseed", "cleared", "rebuilding", "already", "stopping", "notrunning"];
    private static readonly char[] Separators = [',', ';', ' ', '\n', '\r', '\t'];
    public const int MaxListedKingdoms = 500;

    [HttpGet("")]
    public async Task<IActionResult> Index(string? done, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        return View(await PageAsync(CrawlerForm.From(s), s, [], DoneCodes.FirstOrDefault(c => c == done), ct));
    }

    private async Task<AdminCrawlerPageModel> PageAsync(
        CrawlerForm form,
        SiteSettings s,
        IReadOnlyList<string> errors,
        string? done,
        CancellationToken ct
    )
    {
        var (players, alliances) = await search.CountsAsync(ct);
        CrawlerCapacity? capacity = null;
        if (pool is not null)
        {
            await pool.EnsureLoadedAsync(ct);
            capacity = CrawlerCapacity.From(pool.Snapshot(), s, time.GetUtcNow());
        }

        return new AdminCrawlerPageModel(
            form,
            s,
            await crawler.StatsAsync(ct),
            players,
            alliances,
            errors,
            done,
            await rebuild.StatusAsync(ct),
            capacity
        );
    }

    [HttpPost("settings")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save([FromForm] CrawlerForm form, CancellationToken ct)
    {
        var current = await settings.GetAsync(ct);
        var errors = new List<string>();

        if (!Enum.TryParse<CrawlerScope>(form.Scope, ignoreCase: false, out var scope) || !Enum.IsDefined(scope))
            errors.Add("Scope");
        var kingdoms = new List<int>();
        foreach (var part in (form.Kingdoms ?? "").Split(Separators, StringSplitOptions.RemoveEmptyEntries))
        {
            if (IdParsing.TryParseKingdomId(part, out var kid))
                kingdoms.Add(kid);
            else
            {
                errors.Add("Kingdoms");
                break;
            }
        }

        kingdoms = kingdoms.Distinct().ToList();
        if (kingdoms.Count > MaxListedKingdoms)
            errors.Add("Kingdoms");
        if (scope == CrawlerScope.List && kingdoms.Count == 0 && !errors.Contains("Kingdoms"))
            errors.Add("KingdomsEmpty");
        if (scope == CrawlerScope.Home && current.HomeKingdomId is null && form.Enabled)
            errors.Add("NoHome");
        if (!CrawlerForm.Fits("Interval", form.IntervalHours))
            errors.Add("Interval");
        form.PriorityAfterFetchHours ??= current.CrawlerPriorityAfterFetchHours;
        form.PriorityAfterOverdueHours ??= current.CrawlerPriorityAfterOverdueHours;
        if (!CrawlerForm.Fits("PriorityAfterFetch", form.PriorityAfterFetchHours))
            errors.Add("PriorityAfterFetch");
        if (!CrawlerForm.Fits("PriorityAfterOverdue", form.PriorityAfterOverdueHours))
            errors.Add("PriorityAfterOverdue");
        if (!CrawlerForm.Fits("PerDay", form.MaxCallsPerDay))
            errors.Add("PerDay");
        if (!CrawlerForm.Fits("PerMinute", form.MaxCallsPerMinute))
            errors.Add("PerMinute");
        if (!CrawlerForm.Fits("Tick", form.TickSeconds))
            errors.Add("Tick");
        if (!CrawlerForm.Fits("Alliances", form.AlliancesPerKingdom))
            errors.Add("Alliances");
        if (!CrawlerForm.Fits("PageSize", form.KingdomPageSize))
            errors.Add("PageSize");
        if (!CrawlerForm.Fits("Parallelism", form.Parallelism))
            errors.Add("Parallelism");
        // Left out of the form (an older page): keep the current reserve.
        form.VisitorReserve ??= current.InteractiveDailyReserve;
        if (!CrawlerForm.Fits("Reserve", form.VisitorReserve))
            errors.Add("Reserve");
        if (!CrawlerForm.Fits("Retry", form.RetryMinutes))
            errors.Add("Retry");
        // Left out of the form (an older page): keep them.
        form.KeySharePercent ??= current.CrawlerKeySharePercent;
        form.ParallelPerKey ??= current.CrawlerParallelPerKey;
        if (!CrawlerForm.Fits("KeyShare", form.KeySharePercent))
            errors.Add("KeyShare");
        if (!CrawlerForm.Fits("PerKey", form.ParallelPerKey))
            errors.Add("PerKey");
        form.WaitSeconds ??= current.CrawlerWaitSeconds; // left out of the form (an older page): keep it
        if (!CrawlerForm.Fits("Wait", form.WaitSeconds))
            errors.Add("Wait");
        if (!CrawlerForm.Fits("MinChars", form.SearchMinChars))
            errors.Add("MinChars");
        if (!CrawlerForm.Fits("SuggestResults", form.SearchSuggestResults))
            errors.Add("SuggestResults");
        form.SearchRebuildWorkers ??= current.SearchRebuildWorkers; // left out of the form (an older page): keep it
        if (!CrawlerForm.Fits("Workers", form.SearchRebuildWorkers))
            errors.Add("Workers");
        if (!CrawlerForm.Fits("MaxResults", form.SearchMaxResults))
            errors.Add("MaxResults");

        if (errors.Count > 0)
            return View("Index", await PageAsync(form, current, errors, null, ct));

        var next = current with
        {
            CrawlerEnabled = form.Enabled,
            CrawlerScope = scope,
            CrawlerKingdoms = kingdoms,
            CrawlerIntervalHours = form.IntervalHours!.Value,
            CrawlerPriorityAfterFetchHours = form.PriorityAfterFetchHours!.Value,
            CrawlerPriorityAfterOverdueHours = form.PriorityAfterOverdueHours!.Value,
            CrawlerMaxCallsPerDay = form.MaxCallsPerDay!.Value,
            CrawlerMaxCallsPerMinute = form.MaxCallsPerMinute!.Value,
            CrawlerTickSeconds = form.TickSeconds!.Value,
            CrawlerAlliancesPerKingdom = form.AlliancesPerKingdom!.Value,
            CrawlerKingdomPageSize = form.KingdomPageSize!.Value,
            CrawlerParallelism = form.Parallelism!.Value,
            InteractiveDailyReserve = form.VisitorReserve!.Value,
            CrawlerTopPlayers = form.TopPlayers,
            CrawlerPlayerDetails = form.PlayerDetails,
            CrawlerAllianceMembersFull = form.MembersFull,
            CrawlerUnaffiliatedPlayers = form.Unaffiliated,
            CrawlerAutoScale = form.AutoScale,
            CrawlerKeySharePercent = form.KeySharePercent!.Value,
            CrawlerParallelPerKey = form.ParallelPerKey!.Value,
            CrawlerRefreshStored = form.RefreshStored,
            CrawlerRetryMinutes = form.RetryMinutes!.Value,
            CrawlerWaitSeconds = form.WaitSeconds!.Value,
            CrawlerFollowUp = form.FollowUp,
            SearchMinChars = form.SearchMinChars!.Value,
            SearchSuggestResults = form.SearchSuggestResults!.Value,
            SearchMaxResults = form.SearchMaxResults!.Value,
            SearchRebuildWorkers = form.SearchRebuildWorkers!.Value,
        };
        await settings.SaveAsync(next, ct);

        // A different scope means a different set of kingdoms: start the walk over.
        if (next.CrawlerScope != current.CrawlerScope || !next.CrawlerKingdoms.SequenceEqual(current.CrawlerKingdoms))
            await crawler.ClearQueueAsync(ct);
        if (next.CrawlerEnabled)
            crawler.RunNow();
        return Redirect("/admin/crawler?done=saved");
    }

    [HttpPost("run")]
    [ValidateAntiForgeryToken]
    public IActionResult Run()
    {
        crawler.RunNow();
        return Redirect("/admin/crawler?done=run");
    }

    [HttpPost("reseed")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Reseed(CancellationToken ct)
    {
        await crawler.ReseedAsync(time.GetUtcNow(), ct);
        crawler.RunNow();
        return Redirect("/admin/crawler?done=reseed");
    }

    [HttpPost("clear")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Clear(CancellationToken ct)
    {
        await crawler.ClearQueueAsync(ct);
        return Redirect("/admin/crawler?done=cleared");
    }

    [HttpPost("rebuild-search")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RebuildSearch(CancellationToken ct) =>
        // Reading every stored copy takes minutes on a full database: it runs in the background, never in the request.
        Redirect(await rebuild.TryStartAsync(ct) ? "/admin/crawler?done=rebuilding" : "/admin/crawler?done=already");

    /// <summary>Asks the running rebuild to stop; the workers end after the copy each is indexing.</summary>
    [HttpPost("rebuild-search/stop")]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> StopRebuild(CancellationToken ct) =>
        Redirect(await rebuild.RequestStopAsync(ct) ? "/admin/crawler?done=stopping" : "/admin/crawler?done=notrunning");

    /// <summary>The rebuild's progress, polled by the crawler page while one runs.</summary>
    [HttpGet("rebuild-status")]
    public async Task<IActionResult> RebuildStatus(CancellationToken ct)
    {
        var r = await rebuild.StatusAsync(ct);
        return Json(
            new
            {
                state = r.State.ToString().ToLowerInvariant(),
                processed = r.Processed,
                total = r.Total,
                startedUtc = r.StartedUtc,
                finishedUtc = r.FinishedUtc,
                error = r.Error,
                ratePerMinute = r.RatePerMinute,
                etaUtc = r.EtaUtc,
            }
        );
    }

    public static string Num(long v) => v.ToString("N0", CultureInfo.InvariantCulture);
}
