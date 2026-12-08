using System.Globalization;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Localization.Audit;

namespace Kingshot_Utils.Tests.Localization;

/// <summary>
/// The resource files checked as a pair, with the same rules the Languages page uses (<see cref="ResxAuditor"/>): every key in both, no blank value,
/// placeholders that match, plural families with all five suffixes, and no English left in the Arabic file where a translation is expected.
/// </summary>
public class ResourceHealthTests
{
    /// <summary>Texts that are the same in Arabic on purpose: a game or product term that stays Latin (rule R6), a tier name, a unit.</summary>
    private static readonly string[] ArabicMayEqualEnglish =
    [
        "Nav.Tab.Kvk",
        "Players.Vip",
        "Advisor.Field.Vip",
        "Admin.Status.TierMighty",
        "Admin.Keys.Tier.mighty",
        "Admin.Traffic.Routes.P95",
        "Admin.Removals.Uid",
        "Admin.Quota.Stat.Mighty", // the key tier name, as Admin.Status.TierMighty
        "Home.Welcome.Title", // the brand name (Kingdom Command)
        "Notify.Type.target.alert.Body", // only the {text} placeholder: the alert's text is the owner's own
        "Troops.Chip.Tier", // the troop type name ({0}) and the game's tier code (T10), as the game prints it
        "Troops.Chip.TierTg", // the same, with the game's truegold code (TG3)
        "Troops.Chip.Tg", // the troop type name and the game's truegold code
    ];

    private static readonly IReadOnlyDictionary<string, string> English = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("en"))!;
    private static readonly IReadOnlyDictionary<string, string> Arabic = ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("ar"))!;

    private static IReadOnlyList<MissingText> Audit() => ResxAuditor.Compare("ar", English, Arabic, ["Brand.", "Num.", "Lang."]);

    private static string Describe(IEnumerable<MissingText> found) => string.Join(Environment.NewLine, found.Select(p => $"{p.Item}: {p.Problem}").Take(40));

    [Fact]
    public void Both_files_load_and_have_the_same_keys()
    {
        Assert.NotNull(English);
        Assert.NotNull(Arabic);
        Assert.Empty(English.Keys.Except(Arabic.Keys));
        Assert.Empty(Arabic.Keys.Except(English.Keys));
    }

    [Fact]
    public void No_Arabic_value_is_missing_or_blank()
    {
        var bad = Audit().Where(p => p.Problem is AuditProblems.Missing or AuditProblems.Blank).ToList();

        Assert.True(bad.Count == 0, Describe(bad));
    }

    [Fact]
    public void Placeholders_match_in_both_languages_and_a_dual_form_may_drop_the_number()
    {
        var bad = Audit().Where(p => p.Problem == AuditProblems.PlaceholderMismatch).ToList();

        Assert.True(bad.Count == 0, Describe(bad));
        // The dual of a count in Arabic ("دقيقتان") says the number in its form.
        Assert.False(ResxAuditor.PlaceholdersDiffer("Data.UpdatedMinutes.Two", "Updated {0} minutes ago", "قبل دقيقتين"));
        Assert.True(ResxAuditor.PlaceholdersDiffer("Data.UpdatedMinutes.Few", "Updated {0} minutes ago", "قبل دقائق"));
        Assert.True(ResxAuditor.PlaceholdersDiffer("Data.UpdatedMinutes.Two", "Updated {0} minutes ago", "قبل {1} دقيقتين"));
    }

    [Fact]
    public void Every_plural_family_has_all_five_suffixes_in_both_files_and_only_real_families_use_the_suffixes()
    {
        foreach (var (name, table) in new[] { ("en", English), ("ar", Arabic) })
        {
            var families = table
                .Keys.Select(ResxAuditor.PluralPart)
                .Where(p => p is not null)
                .GroupBy(p => p!.Value.Base)
                .ToList();
            Assert.NotEmpty(families);
            foreach (var family in families)
            {
                var have = family.Select(p => p!.Value.Category).ToHashSet();
                Assert.True(Plural.Suffixes.All(have.Contains), $"{name}: {family.Key} has {string.Join(",", have)}");
            }
        }

        Assert.DoesNotContain(Audit(), p => p.Problem == AuditProblems.PluralIncomplete);
    }

    [Fact]
    public void No_English_is_left_in_the_Arabic_file_where_a_translation_is_expected()
    {
        var stray = Audit().Where(p => p.Problem == AuditProblems.SameAsDefault && !ArabicMayEqualEnglish.Contains(p.Item)).ToList();

        Assert.True(stray.Count == 0, "Translate these or add them to ArabicMayEqualEnglish with a reason:" + Environment.NewLine + Describe(stray));
    }

    [Fact]
    public void An_Arabic_value_with_Latin_words_also_has_Arabic_letters_unless_it_is_a_listed_term()
    {
        var latinOnly = Arabic
            .Where(kv => !ArabicMayEqualEnglish.Contains(kv.Key))
            .Where(kv => System.Text.RegularExpressions.Regex.IsMatch(kv.Value, "[A-Za-z]{4,}") && !System.Text.RegularExpressions.Regex.IsMatch(kv.Value, "[؀-ۿ]"))
            .Select(kv => kv.Key)
            // A format string, not words.
            .Where(k => k != "Advisor.TimeFormat")
            .ToList();

        Assert.True(latinOnly.Count == 0, string.Join(Environment.NewLine, latinOnly));
    }

    [Fact]
    public void Compare_finds_each_kind_of_problem()
    {
        var reference = new Dictionary<string, string>
        {
            ["A"] = "Hello {0}",
            ["B"] = "Second",
            ["C"] = "Third",
            ["Brand.Name"] = "Kingdom Command",
            ["Same"] = "Same text",
            ["N.One"] = "one", ["N.Two"] = "two", ["N.Few"] = "few", ["N.Many"] = "many", ["N.Other"] = "other",
        };
        var target = new Dictionary<string, string>
        {
            ["A"] = "مرحبا",
            ["B"] = "  ",
            ["Brand.Name"] = "Kingdom Command",
            ["Same"] = "Same text",
            ["N.One"] = "x", ["N.Two"] = "x", ["N.Other"] = "x",
        };

        var found = ResxAuditor.Compare("ar", reference, target, ["Brand."]).Select(p => (p.Item, p.Problem)).ToList();

        Assert.Contains(("A", AuditProblems.PlaceholderMismatch), found);
        Assert.Contains(("B", AuditProblems.Blank), found);
        Assert.Contains(("C", AuditProblems.Missing), found);
        Assert.Contains(("Same", AuditProblems.SameAsDefault), found);
        Assert.Contains(("N", AuditProblems.PluralIncomplete), found);
        Assert.DoesNotContain(found, f => f.Item == "Brand.Name");
    }

    [Fact]
    public void A_culture_with_no_file_has_every_key_missing_and_a_regional_culture_uses_its_language_file()
    {
        Assert.Null(ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("fr")));
        Assert.Equal(English.Count, ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("en-GB"))!.Count);
        Assert.Equal(Arabic["Nav.Home"], ResxAuditor.ReadCulture(CultureInfo.GetCultureInfo("ar-SA"))!["Nav.Home"]);

        var all = ResxAuditor.Compare("fr", English, null, []);
        Assert.Equal(English.Count, all.Count(p => p.Problem == AuditProblems.Missing));
    }
}
