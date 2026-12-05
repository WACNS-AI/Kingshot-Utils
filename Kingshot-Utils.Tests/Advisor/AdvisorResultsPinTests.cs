using System.Net;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Accounts;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Advisor;

/// <summary>
/// The advisor's answers for a fixed set of entries, pinned before the page was rebuilt (stage 4, task 5) so the rebuild could
/// not change a number or a sentence. Each case posts entries that reach one part of the plan (the TC26 checklist and its
/// shortfall, the promotion comparison, the event guidance, the upgrade route) on a fixed clock, then reads the page's visible
/// text outside the form and checks every number and sentence the plan shows for them.
/// </summary>
public sealed class AdvisorResultsPinTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 12, 0, 0, TimeSpan.Zero);

    private static SiteFactory NewSite() =>
        TestSignInStartupFilter
            .UseTestSignIn(new SiteFactory())
            .WithConfig("Jobs:Enabled", "false")
            .ConfigureTestServices(services => services.AddSingleton<TimeProvider>(new FakeTimeProvider(Now)));

    /// <summary>TC25 with Range behind, a feasible promotion inside its scoring window, and an active confirmed event.</summary>
    internal static Dictionary<string, string> ChecklistEntries() =>
        new()
        {
            ["Account.TownCenter"] = "25",
            ["Account.Embassy"] = "25",
            ["Account.Range"] = "24",
            ["Account.BuilderAvailable"] = "true",
            ["Account.Bread"] = "90000000",
            ["Account.BreadInChests"] = "1000000",
            ["Account.Wood"] = "50000000",
            ["Account.Stone"] = "21000000",
            ["Account.Iron"] = "1000000",
            ["Account.IronInChests"] = "200000",
            ["Account.GeneralMinutes"] = "600",
            ["Account.TrainingMinutes"] = "400",
            ["Account.GeneralReserveMinutes"] = "100",
            ["Account.TrainingReserveMinutes"] = "50",
            ["Account.Priority"] = "EventRewards",
            ["Account.ScoringActivity"] = "Training",
            ["Account.EventPlanningHours"] = "48",
            ["Account.Promotion.TroopType"] = "Archers",
            ["Account.Promotion.SourceTier"] = "7",
            ["Account.Promotion.TargetTier"] = "8",
            ["Account.Promotion.Count"] = "100",
            ["Account.Promotion.Bread"] = "100",
            ["Account.Promotion.Wood"] = "200",
            ["Account.Promotion.Stone"] = "0",
            ["Account.Promotion.Iron"] = "0",
            ["Account.Promotion.DurationMinutes"] = "74",
            ["Account.Promotion.PointsPerTroop"] = "9",
            ["Account.Promotion.CurrentPoints"] = "1200",
            ["Account.Promotion.TargetPoints"] = "2000",
            ["Account.Promotion.ScoringConfirmed"] = "true",
            ["Account.Promotion.StartsUtc"] = "2026-11-27T11:40",
            ["Account.Promotion.EndsUtc"] = "2026-11-27T13:00",
            ["Account.Troops[0].Infantry"] = "30",
            ["Account.Troops[6].Archers"] = "200",
            ["Account.EventName"] = "Hall of Governors",
            ["Account.EventStartUtc"] = "2026-11-27T11:00",
            ["Account.EventEndUtc"] = "2026-11-27T20:00",
            ["Account.EventConfirmed"] = "true",
        };

    /// <summary>A T9 archer goal on two builders with a deadline and construction speed, during day two of a confirmed KvK prep.</summary>
    internal static Dictionary<string, string> RouteEntries() =>
        new()
        {
            ["Account.TownCenter"] = "25",
            ["Account.Embassy"] = "24",
            ["Account.Range"] = "24",
            ["Account.Bread"] = "0",
            ["Account.Wood"] = "0",
            ["Account.Stone"] = "0",
            ["Account.Iron"] = "0",
            ["Account.ConstructionSpeed"] = "20",
            ["Account.ResearchMinutes"] = "1000",
            ["Account.ResearchReserveMinutes"] = "200",
            ["Account.Priority"] = "Balanced",
            ["Account.UpgradeGoal.Target"] = "T9",
            ["Account.UpgradeGoal.TroopType"] = "Archers",
            ["Account.UpgradeGoal.Builders"] = "2",
            ["Account.UpgradeGoal.BuilderReadyUtc"] = "2026-11-27T18:00",
            ["Account.UpgradeGoal.DeadlineUtc"] = "2026-12-20T00:00",
            ["Account.EventName"] = "KvK",
            ["Account.EventStartUtc"] = "2026-11-26T00:00",
            ["Account.EventEndUtc"] = "2026-12-01T00:00",
            ["Account.EventConfirmed"] = "true",
            ["Account.IsKvkPrep"] = "true",
        };

    public static TheoryData<string, string[]> Cases() =>
        new()
        {
            {
                "checklist",
                [
                    "Next step Promote 100 archers from T7 to T8 at or after Nov 27, 12:00 UTC if the relevant training queue is free. Budget at least 15 minutes of speedups.",
                    "Then Bring Embassy and Range to level 25. Check their costs before reserving resources for TC26.",
                    "Estimated batch points 900",
                    "Points still needed after the batch 0",
                    "Minimum troops needed at this scoring rate 89",
                    "Speedups needed (minutes) 15",
                    "Speedups above reserves (minutes) 850",
                    "T9 needs Town Center 26 and Range 26.",
                    "Recorded levels are TC 25 and Range 24.",
                    "Recorded troops 230",
                    "Range 24 Complete",
                    "Town Center 25 Complete",
                    "Embassy 25 Complete",
                    "Range 25 Pending",
                    "Town Center 26 Pending",
                    "Bread 9,000,000",
                    "Wood 50,000,000",
                    "Stone 0",
                    "Iron 4,000,000",
                    "Hall of Governors · 2026-11-27 11:00 UTC · Confirmed in game",
                    "Check the active stage and reward milestones in game before spending.",
                ]
            },
            {
                "route",
                [
                    "Next step Check the in-game quote and prepare to start Embassy 25.",
                    "Then KvK prep: queue research that earns points and compare the reward with your speedup budget. You have 800 minutes recorded above your reserves.",
                    "Estimated unlock Dec 27, 19:30 UTC",
                    "Estimated unlock is after the deadline, Dec 20, 00:00 UTC.",
                    "Show 4 upgrade steps",
                    "Embassy 25 Start Nov 27, 12:00 UTC. Finish Dec 7, 14:11 UTC.",
                    "Range 25 Start Nov 27, 18:00 UTC. Finish Nov 30, 01:02 UTC.",
                    "Town Center 26 Start Dec 7, 14:11 UTC. Finish Dec 25, 04:13 UTC.",
                    "Range 26 Start Dec 25, 04:13 UTC. Finish Dec 27, 19:30 UTC.",
                    "Bread 16,000,000",
                    "Wood 16,000,000",
                    "Stone 3,200,000",
                    "Iron 810,000",
                    "KvK · 2026-11-26 00:00 UTC · Confirmed in game",
                    "Research — check which research upgrades and speedups score.",
                ]
            },
        };

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task The_plan_shows_the_same_numbers_and_sentences_for_the_same_entries(string entries, string[] expected)
    {
        using var site = NewSite();
        var player = await UserSession.SignedInAsync(site, SignInFlowTests.Id("Google", "advisor-pin-" + entries));
        var entered = entries == "checklist" ? ChecklistEntries() : RouteEntries();
        Assert.Equal(HttpStatusCode.Redirect, (await SaveAsync(player, entered)).StatusCode);

        var text = ResultText(await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync());
        var missing = expected.Where(line => !text.Contains(line, StringComparison.Ordinal)).ToList();
        Assert.True(missing.Count == 0, $"missing:\n{string.Join("\n", missing)}\nin: {text}");
    }

    /// <summary>
    /// Posts the advisor form as the page renders it, with <paramref name="entered"/> typed over it: every control the page offers
    /// is sent (so the eleven troop rows and the hidden twins of the boxes go too), and each entry must name a control on the page.
    /// <paramref name="pressed"/> is the name and value of the button pressed, when it has one.
    /// </summary>
    internal static async Task<HttpResponseMessage> SaveAsync(
        UserSession player,
        IReadOnlyDictionary<string, string> entered,
        KeyValuePair<string, string>? pressed = null
    )
    {
        var form = Admin.RenderedForm.One(await (await player.GetAsync("/advisor")).Content.ReadAsStringAsync(), "/advisor");
        var fields = form
            .Fields.Where(p => p.Key != "__RequestVerificationToken" && !entered.ContainsKey(p.Key))
            .Select(p => new KeyValuePair<string, string>(p.Key, AsBrowserSends(p.Value)))
            .ToList();
        foreach (var (name, value) in entered)
        {
            Assert.Contains(name, form.Names);
            fields.Add(new(name, value));
        }
        if (pressed is { } button)
            fields.Add(button);
        return await player.PostFormPairsAsync("/advisor", "/advisor", fields);
    }

    /// <summary>A browser drops the one line break that follows a textarea's opening tag; the rendered text keeps it.</summary>
    internal static string AsBrowserSends(string value) =>
        value.StartsWith("\r\n", StringComparison.Ordinal) ? value[2..]
        : value.StartsWith('\n') ? value[1..]
        : value;

    /// <summary>
    /// What the page says outside the advisor form, as a reader sees it: tags dropped, entities decoded, white space collapsed,
    /// and every element boundary read as a space (so a label and its value in two cells read "Label value").
    /// </summary>
    internal static string ResultText(string html)
    {
        var main = Regex.Match(html, "<main\\b.*?</main>", RegexOptions.Singleline).Value;
        var outsideForm = Regex.Replace(main, "<form\\b[^>]*action=\"/advisor\"[^>]*>.*?</form>", " ", RegexOptions.Singleline);
        var noScripts = Regex.Replace(outsideForm, "<(script|style)\\b.*?</\\1>", " ", RegexOptions.Singleline);
        var text = WebUtility.HtmlDecode(Regex.Replace(noScripts, "<[^>]+>", " "));
        // Bidi isolation marks around numbers and dates are invisible; a reader does not see them.
        text = Regex.Replace(text, "[\u2066-\u2069\u200E\u200F]", "");
        return Regex.Replace(text, "\\s+", " ").Trim();
    }
}
