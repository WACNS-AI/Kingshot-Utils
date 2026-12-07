using System.Globalization;
using System.Net;
using Kingshot_Utils.Localization.Audit;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Admin;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Kingshot_Utils.Tests.Localization;

public class LocalizationAuditTests
{
    private sealed class FakeSource(string key, params MissingText[] found) : ILocalizedTextSource
    {
        public int Calls;
        public string SourceKey => key;
        public string LabelKey => "Admin.Languages.Source." + key;

        public Task<IReadOnlyList<MissingText>> FindMissingAsync(IReadOnlyList<CultureInfo> enabled, CultureInfo defaultCulture, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<MissingText>>(found);
        }
    }

    private sealed class ThrowingSource : ILocalizedTextSource
    {
        public string SourceKey => "bad";
        public string LabelKey => "Admin.Languages.Source.bad";

        public Task<IReadOnlyList<MissingText>> FindMissingAsync(IReadOnlyList<CultureInfo> enabled, CultureInfo defaultCulture, CancellationToken ct) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class FixedSettings(SiteSettings settings) : ISiteSettingsService
    {
        public SiteSettings Current { get; set; } = settings;

        public Task<SiteSettings> GetAsync(CancellationToken ct = default) => Task.FromResult(Current);

        public Task SaveAsync(SiteSettings s, CancellationToken ct = default)
        {
            Current = s;
            return Task.CompletedTask;
        }
    }

    private static MissingText Problem(string source, string item, string culture, string problem = AuditProblems.Missing, string? text = null) =>
        new(source, item, culture, problem, null, text);

    private static (LocalizationAudit Audit, Microsoft.Extensions.Time.Testing.FakeTimeProvider Clock, FixedSettings Site) Build(
        IEnumerable<ILocalizedTextSource> sources,
        int cacheMinutes = 10
    )
    {
        var clock = new Microsoft.Extensions.Time.Testing.FakeTimeProvider();
        var site = new FixedSettings(new SiteSettings { EnabledCultures = ["en", "ar"], DefaultCulture = "en" });
        var settings = new StubSettings(cacheMinutes);
        return (new LocalizationAudit(sources, site, settings, clock, NullLogger<LocalizationAudit>.Instance), clock, site);
    }

    [Fact]
    public async Task The_matrix_counts_problems_per_source_and_culture_and_information_does_not_count()
    {
        var src = new FakeSource(
            "x",
            Problem("x", "a", "ar"),
            Problem("x", "b", "ar", AuditProblems.Blank),
            Problem("x", "c", "ar", AuditProblems.PlaceholderMismatch),
            Problem("x", "d", "ar", AuditProblems.SameAsDefault)
        );
        var (audit, _, _) = Build([src]);

        var r = await audit.RunAsync();

        Assert.Equal(["en", "ar"], r.Cultures);
        Assert.Equal("en", r.DefaultCulture);
        Assert.Equal(3, r.Count("x", "ar"));
        Assert.Equal(1, r.Info("x", "ar"));
        Assert.Equal(0, r.Count("x", "en"));
        Assert.Equal(2, r.MissingOrBlank("ar"));
        Assert.Equal(2, (await audit.CountProblemsAsync())["ar"]);
        Assert.DoesNotContain("en", (await audit.CountProblemsAsync()).Keys);
    }

    [Fact]
    public async Task The_result_is_cached_until_it_expires_or_is_invalidated()
    {
        var src = new FakeSource("x");
        var (audit, clock, _) = Build([src], cacheMinutes: 10);

        await audit.RunAsync();
        await audit.RunAsync();
        Assert.Equal(1, src.Calls);

        clock.Advance(TimeSpan.FromMinutes(11));
        await audit.RunAsync();
        Assert.Equal(2, src.Calls);

        audit.Invalidate();
        await audit.RunAsync();
        Assert.Equal(3, src.Calls);
    }

    [Fact]
    public async Task A_changed_language_list_makes_a_new_run_and_a_source_that_fails_is_left_out()
    {
        var src = new FakeSource("x");
        var (audit, _, site) = Build([src, new ThrowingSource()]);

        var first = await audit.RunAsync();
        Assert.Equal(["x"], first.Sources.Select(s => s.Key));

        site.Current = site.Current with { EnabledCultures = ["en", "ar", "fr"] };
        var second = await audit.RunAsync();
        Assert.Equal(["en", "ar", "fr"], second.Cultures);
        Assert.Equal(2, src.Calls);
    }

    [Fact]
    public async Task The_default_language_comes_first_whatever_the_order_of_the_setting()
    {
        var (audit, _, site) = Build([new FakeSource("x")]);
        site.Current = site.Current with { EnabledCultures = ["ar", "en"], DefaultCulture = "en" };

        Assert.Equal(["en", "ar"], (await audit.RunAsync()).Cultures);
    }

    [Fact]
    public void The_csv_lists_missing_and_blank_with_the_default_text_and_guards_formulas_and_quotes()
    {
        var result = new AuditResult(
            ["en", "ar"],
            "en",
            [new AuditSource("x", "k")],
            [
                Problem("x", "Page.Title", "ar", AuditProblems.Missing, "Say \"hello\", friend"),
                Problem("x", "Other", "ar", AuditProblems.Blank, "=SUM(1)"),
                Problem("x", "Skipped", "ar", AuditProblems.SameAsDefault, "info"),
                Problem("x", "Skipped2", "ar", AuditProblems.PlaceholderMismatch, "mismatch"),
            ],
            [],
            DateTime.UtcNow
        );

        var csv = LocalizationAudit.ToCsv(result);

        Assert.StartsWith("\uFEFFkey,default text,language\r\n", csv);
        Assert.Contains("\"x:Page.Title\",\"Say \"\"hello\"\", friend\",\"ar\"\r\n", csv);
        Assert.Contains("\"'=SUM(1)\"", csv);
        Assert.DoesNotContain("Skipped", csv);
        Assert.DoesNotContain("ar", LocalizationAudit.ToCsv(result, "fr").Replace("language", ""));
    }

    [Fact]
    public async Task A_third_language_adds_a_column_with_no_code_change_and_names_the_missing_file()
    {
        using var f = new SiteFactory();
        var site = f.Services.GetRequiredService<ISiteSettingsService>();
        await site.SaveAsync((await site.GetAsync()) with { EnabledCultures = ["en", "ar", "fr"] });
        var audit = f.Services.GetRequiredService<ILocalizationAudit>();

        var r = await audit.RunAsync();

        Assert.Equal(["en", "ar", "fr"], r.Cultures);
        Assert.Equal(["fr"], r.CulturesWithoutResx);
        Assert.Contains(r.Sources, s => s.Key == "resx");
        Assert.Contains(r.Sources, s => s.Key == "sitename");
        Assert.Contains(r.Sources, s => s.Key == "eventtypes");
        Assert.True(r.Count("resx", "fr") > 3000);
        Assert.Equal(0, r.Count("resx", "ar"));
        Assert.Equal(1, r.Count("sitename", "fr"));
        Assert.True(r.Count("eventtypes", "fr") > 0);
        Assert.Contains(r.Problems, p => p.SourceKey == "eventtypes" && p.Culture == "fr" && p.Href!.StartsWith("/admin/event-types/", StringComparison.Ordinal));
        Assert.Equal(0, r.Count("sitename", "ar"));
    }

    [Fact]
    public async Task The_page_shows_the_matrix_the_detail_the_csv_and_the_missing_file_banners_and_rechecks()
    {
        using var f = new SiteFactory();
        var site = f.Services.GetRequiredService<ISiteSettingsService>();
        await site.SaveAsync((await site.GetAsync()) with { EnabledCultures = ["en", "ar", "fr"] });
        var owner = await AdminSession.SignedInAsync(f);

        var page = await (await owner.GetAsync("/admin/languages")).Content.ReadAsStringAsync();
        Assert.Contains("data-language-col=\"fr\"", page);
        Assert.Contains("data-language-source=\"resx\"", page);
        Assert.Contains("data-language-cell=\"sitename:fr\"", page);
        Assert.Contains("data-language-no-file=\"fr\"", page);
        Assert.Contains("There is no translation file for &#x27;fr&#x27;", page);
        Assert.Contains("data-language-rule=\"R10\"", page);
        Assert.Contains("data-setting=\"i18n.number_styles\"", page);

        var detail = await (await owner.GetAsync("/admin/languages?source=eventtypes&culture=fr&problem=missing")).Content.ReadAsStringAsync();
        Assert.Contains("data-language-detail=\"eventtypes:fr\"", detail);
        Assert.Contains("data-language-problem=\"missing\"", detail);

        var settingsPage = await (await owner.GetAsync("/admin/settings")).Content.ReadAsStringAsync();
        Assert.Contains("data-language-no-file=\"fr\"", settingsPage);

        var csv = await owner.GetAsync("/admin/languages/missing.csv?culture=fr");
        Assert.Equal(HttpStatusCode.OK, csv.StatusCode);
        Assert.Equal("text/csv", csv.Content.Headers.ContentType!.MediaType);
        var text = await csv.Content.ReadAsStringAsync();
        Assert.Contains("\"sitename:SiteName\"", text);
        Assert.DoesNotContain(",\"ar\"\r\n", text);

        var recheck = await owner.PostFormAsync("/admin/languages", "/admin/languages/recheck", []);
        Assert.Equal(HttpStatusCode.Redirect, recheck.StatusCode);
        Assert.Equal("/admin/languages?done=rechecked", recheck.Headers.Location!.OriginalString);
    }

    [Fact]
    public async Task The_page_is_for_the_owner_only()
    {
        using var f = new SiteFactory();
        using var guest = f.CreateClient(new Microsoft.AspNetCore.Mvc.Testing.WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var res = await guest.GetAsync("/admin/languages");

        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
    }

    private sealed class StubSettings(int cacheMinutes) : ISettings
    {
        public Task<T> GetAsync<T>(SettingKey<T> key, CancellationToken ct = default) => Task.FromResult(Current(key));

        public T Current<T>(SettingKey<T> key) =>
            key.Key switch
            {
                "i18n.audit.cache_minutes" => SettingValues.Coerce<T>(cacheMinutes),
                "i18n.audit.same_as_english_ok" => SettingValues.Coerce<T>((IReadOnlyList<string>)["Brand."]),
                _ => throw new KeyNotFoundException(key.Key),
            };

        public Task<SettingResult> SetAsync(string key, string json, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task ResetAsync(string key, string? by, CancellationToken ct = default) => throw new NotSupportedException();

        public Task<IReadOnlyList<SettingState>> ListAsync(string? group, string? query, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
