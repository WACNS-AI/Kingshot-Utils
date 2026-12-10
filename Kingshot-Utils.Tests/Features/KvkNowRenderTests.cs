using System.Globalization;
using Kingshot_Utils.Features;
using Kingshot_Utils.Features.Home;
using Kingshot_Utils.Features.Insights;
using Kingshot_Utils.Features.Kvk;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Kingshot_Utils.Tests.Features;

/// <summary>The KvK-now card of Home (S9-c) drawn from a model: every state, in English and Arabic.</summary>
public class KvkNowRenderTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    private static KvkVm Scores()
    {
        var need = VerdictFactory.Create(KvkVerdictBuilder.NeedId, VerdictSeverity.Warn, "Kvk.Verdict.Need", new Dictionary<string, object?> { ["points"] = 2_100_000L }, 70);
        return new KvkVm
        {
            Kid = 241,
            OpponentKid = 238,
            ScoresAvailable = true,
            HomeScore = 84_600_000,
            OpponentScore = 79_100_000,
            Days =
            [
                new(1, "I", KvkDayStatus.Ended, 10, 5, 0.6, KvkDayOutcome.Win, null, Now.AddDays(-1).ToString("O")),
                new(2, "II", KvkDayStatus.InProgress, 3, 5, 0.4, KvkDayOutcome.None, null, Now.AddHours(4).ToString("O")),
                new(3, "III", KvkDayStatus.Soon, null, null, null, KvkDayOutcome.None, null, null),
            ],
            Verdict = new KvkVerdictVm([need], false, null),
        };
    }

    [Theory]
    [InlineData("en")]
    [InlineData("ar")]
    public async Task The_scores_state_draws_the_split_the_verdict_and_one_pill_per_day(string culture)
    {
        using var site = new SiteFactory();
        var vm = new KvkNowVm(KvkNowState.Scores, 241, Scores(), true, true, Now);

        var html = await RenderAsync(site, vm, culture);

        Assert.Contains("data-section=\"kvk-now\"", html);
        Assert.Contains("data-kvk-live", html);
        Assert.Contains("href=\"/kvk/241\"", html);
        Assert.Contains("class=\"k-kvk-split\"", html);
        Assert.Contains("data-kvk-verdict", html);
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Count(html, "data-day-cell=\""));
        Assert.Contains("data-day-result=\"win\"", html);
        Assert.Contains("data-day-state=\"inprogress\"", html);
        Assert.Contains("data-day-mark=\"win\"", html);
        if (culture == "ar")
            Assert.Contains("حرب الممالك الآن", html);
        else
            Assert.Contains("KvK now", html);
    }

    [Fact]
    public async Task Without_the_verdicts_gate_the_two_plain_facts_replace_the_sentence()
    {
        using var site = new SiteFactory();
        var vm = new KvkNowVm(KvkNowState.Scores, 241, Scores() with { Days = Scores().Days.Take(1).ToList() }, false, false, Now);

        var html = await RenderAsync(site, vm, "en");

        Assert.DoesNotContain("data-verdict=\"kvk.need\"", html);
        Assert.Contains("data-kvk-verdict", html);
    }

    [Theory]
    [InlineData(KvkNowState.Bye, "data-kvk-bye")]
    [InlineData(KvkNowState.NoCopy, "data-kvk-nocopy")]
    [InlineData(KvkNowState.ScoresNotPublished, "data-state=\"scores-not-published\"")]
    [InlineData(KvkNowState.Failed, "data-home-failed")]
    public async Task Each_other_state_says_one_line(KvkNowState state, string marker)
    {
        using var site = new SiteFactory();

        var html = await RenderAsync(site, new KvkNowVm(state, 241, new KvkVm { Kid = 241, Bye = true }, false, true, null), "en");

        Assert.Contains(marker, html);
    }

    [Fact]
    public async Task Hidden_draws_nothing()
    {
        using var site = new SiteFactory();

        Assert.True(string.IsNullOrWhiteSpace(await RenderAsync(site, KvkNowVm.Hidden(241), "en")));
    }

    private static async Task<string> RenderAsync(SiteFactory site, KvkNowVm model, string culture)
    {
        using var scope = site.Services.CreateScope();
        var http = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        http.Request.Path = "/";
        var actionContext = new ActionContext(http, new RouteData(), new ActionDescriptor());
        var engine = scope.ServiceProvider.GetRequiredService<IRazorViewEngine>();
        var found = engine.GetView(null, "~/Features/Home/Views/Home/_KvkNow.cshtml", isMainPage: false);
        Assert.True(found.Success, "the KvK now partial was not found");

        var before = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(culture);
        try
        {
            await using var writer = new StringWriter();
            var data = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()) { Model = model };
            var context = new ViewContext(
                actionContext,
                found.View,
                data,
                new TempDataDictionary(http, scope.ServiceProvider.GetRequiredService<ITempDataProvider>()),
                writer,
                new HtmlHelperOptions()
            );
            await found.View.RenderAsync(context);
            return writer.ToString();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = before;
        }
    }
}
