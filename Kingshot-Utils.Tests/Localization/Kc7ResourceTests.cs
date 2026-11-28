using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Kingshot_Utils.Tests.Localization;

/// <summary>
/// Batch 7 (account and system) strings: every key exists in English and Arabic, Arabic is really Arabic, placeholders
/// match, and the delimited kc batch 7 block is present once in each resource file.
/// </summary>
public class Kc7ResourceTests
{
    private static readonly string[] Kc7Keys =
    {
        "Kc7.Account.Eyebrow",
        "Kc7.Account.Summary.Player",
        "Kc7.Account.Summary.Home",
        "Kc7.Account.Summary.Plan",
        "Kc7.Account.Summary.NotSet",
        "Kc7.Account.Danger.Title",
        "Kc7.Account.Unlink.Ask",
        "Kc7.Account.Unlink.Body",
        "Kc7.Account.Unlink.Confirm",
        "Kc7.SignIn.Tagline",
        "Kc7.SignIn.NoPassword",
        "Kc7.Claim.Step",
        "Kc7.Plans.YourPlan",
        "Kc7.Plans.SignInHint",
        "Kc7.Plans.UnlocksCount",
        "Kc7.Privacy.Summary.Title",
        "Kc7.Privacy.Summary.Body",
        "Kc7.Delete.Irreversible",
        "Kc7.Status.Code",
        "Kc7.Status.NotFound.Players",
        "Kc7.Gate.Locked",
    };

    private static readonly Regex ArabicLetter = new(@"\p{IsArabic}", RegexOptions.Compiled);

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string ResxPath(string fileName) => Path.Combine(RepoRoot(), "Kingshot-Utils", "Resources", fileName);

    private static string EnPath => ResxPath("SharedResource.resx");

    private static string ArPath => ResxPath("SharedResource.ar.resx");

    private static Dictionary<string, string> Values(string path)
    {
        var doc = XDocument.Load(path);
        return doc.Root!.Elements("data")
            .Where(e => e.Attribute("name") is not null)
            .GroupBy(e => e.Attribute("name")!.Value)
            .ToDictionary(g => g.Key, g => g.First().Element("value")?.Value ?? string.Empty);
    }

    [Fact]
    public void Every_kc7_key_exists_in_english_and_arabic()
    {
        var en = Values(EnPath);
        var ar = Values(ArPath);

        foreach (var key in Kc7Keys)
        {
            Assert.True(en.ContainsKey(key), $"English is missing {key}");
            Assert.True(ar.ContainsKey(key), $"Arabic is missing {key}");
        }
    }

    [Fact]
    public void Arabic_values_are_non_empty_and_contain_arabic_letters()
    {
        var ar = Values(ArPath);

        foreach (var key in Kc7Keys)
        {
            var value = ar[key];
            Assert.False(string.IsNullOrWhiteSpace(value), $"Arabic value for {key} is empty");
            Assert.Matches(ArabicLetter, value);
        }
    }

    [Fact]
    public void Placeholders_match_between_english_and_arabic()
    {
        var en = Values(EnPath);
        var ar = Values(ArPath);

        foreach (var key in Kc7Keys)
        {
            Assert.Equal(en[key].Contains("{0}"), ar[key].Contains("{0}"));
        }
    }

    [Fact]
    public void Kc7_block_markers_occur_once_in_both_files()
    {
        foreach (var path in new[] { EnPath, ArPath })
        {
            var text = File.ReadAllText(path);
            Assert.Equal(1, CountOccurrences(text, "<!-- kc batch 7 -->"));
            Assert.Equal(1, CountOccurrences(text, "<!-- end kc batch 7 -->"));
        }
    }

    private static int CountOccurrences(string text, string needle)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(needle, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += needle.Length;
        }

        return count;
    }
}
