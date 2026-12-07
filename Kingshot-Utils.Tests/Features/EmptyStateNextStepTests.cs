using System.Text;
using System.Text.RegularExpressions;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Features;

/// <summary>
/// DC-5: every empty state offers a next step. A source scan lists each <c>new KEmptyVm(</c> in the views; a call whose action link is
/// <c>null</c> (and that has no refresh key) fails unless its file is an owner page (an Admin view) or is on the allow-list below,
/// each with the reason the page needs no action.
/// </summary>
public class EmptyStateNextStepTests
{
    /// <summary>Files whose empty state has no action, and why. A file leaves this list when it gains a next step.</summary>
    private static readonly Dictionary<string, string> Allowed = new()
    {
        ["Features/Alliances/Views/Alliances/Search.cshtml"] = "a search with no hits: the search box is on the same page",
        ["Features/Players/Views/Players/Search.cshtml"] = "a search with no hits: the search box is on the same page",
        ["Features/Kvk/Views/Kvk/Index.cshtml"] = "KvK for a kingdom with no season: the page's kingdom picker sits above",
        ["Features/Kvk/Views/Kvk/Matchups.cshtml"] = "no pairings: the page's filter bar sits above",
        ["Features/Kingdoms/Views/Kingdoms/Index.cshtml"] = "the list is filled by the data refresh: the page's lookup form sits above",
        ["Features/Kingdoms/Views/Kingdoms/Leaderboard.cshtml"] = "the board is filled by the data refresh: the tabs sit above",
        ["Features/Events/Views/Events/Index.cshtml"] = "the kingdom's own event list: the hub's kingdom form sits above",
        ["Features/GiftCodes/Views/GiftCodes/Index.cshtml"] = "no active codes: the page lists past codes below",
        ["Features/GiftCodes/Views/GiftCodes/Me.cshtml"] = "the player's own list: the claim form sits above",
        ["Features/History/Views/History/Quiet.cshtml"] = "a filter result: the picker sits above",
        ["Features/Players/Views/Players/Profile.cshtml"] = "no ranks for a player: a section of a profile, not a list",
        ["Features/Home/Views/Home/_IntelFeed.cshtml"] = "a feed card on Home: it fills as the site sees changes",
        ["Features/Changelog/Views/Changelog/Index.cshtml"] = "nothing published yet: entries come from the owner, a visitor has nothing to do",
    };

    private static string Root => RepoPaths.AppRoot();

    private static IEnumerable<string> Views() =>
        Directory
            .EnumerateFiles(Path.Combine(Root, "Features"), "*.cshtml", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(Root, "Views"), "*.cshtml", SearchOption.AllDirectories))
            .Where(p => !p.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !p.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    private static string Rel(string path) => Path.GetRelativePath(Root, path).Replace('\\', '/');

    private static bool OwnerPage(string rel) =>
        rel.Split('/').Any(seg => seg.StartsWith("Admin", StringComparison.Ordinal)) || rel.Contains("/StyleGuide/");

    /// <summary>The arguments of each <c>new KEmptyVm(...)</c> call, split at the top level.</summary>
    internal static IEnumerable<List<string>> Calls(string source)
    {
        foreach (Match m in Regex.Matches(source, @"new KEmptyVm\("))
        {
            var args = new List<string>();
            var depth = 1;
            var sb = new StringBuilder();
            var quote = '\0';
            for (var i = m.Index + m.Length; i < source.Length && depth > 0; i++)
            {
                var c = source[i];
                if (quote != '\0')
                {
                    sb.Append(c);
                    if (c == '\\')
                        sb.Append(source[++i]);
                    else if (c == quote)
                        quote = '\0';
                    continue;
                }
                if (c is '"' or '\'')
                {
                    quote = c;
                    sb.Append(c);
                }
                else if (c is '(' or '[' or '{')
                {
                    depth++;
                    sb.Append(c);
                }
                else if (c is ')' or ']' or '}')
                {
                    depth--;
                    if (depth > 0)
                        sb.Append(c);
                }
                else if (c == ',' && depth == 1)
                {
                    args.Add(sb.ToString().Trim());
                    sb.Clear();
                }
                else
                    sb.Append(c);
            }
            args.Add(sb.ToString().Trim());
            yield return args;
        }
    }

    private static bool HasNextStep(List<string> args) => args.Count > 2 && args[2] != "null" || args.Count > 4 && args[4] != "null";

    [Fact]
    public void Every_empty_state_has_a_next_step_or_is_allowed()
    {
        var bad = new List<string>();
        var seen = 0;
        foreach (var path in Views())
        {
            var rel = Rel(path);
            foreach (var args in Calls(File.ReadAllText(path)))
            {
                seen++;
                if (!HasNextStep(args) && !OwnerPage(rel) && !Allowed.ContainsKey(rel))
                    bad.Add($"{rel}: {args[0]}");
            }
        }

        Assert.True(seen > 20, "the scan found the empty states");
        Assert.True(bad.Count == 0, "Empty states with no next step (add an action or list the file with a reason):\n" + string.Join("\n", bad));
    }

    [Fact]
    public void The_allow_list_has_no_stale_entries()
    {
        foreach (var (rel, reason) in Allowed)
        {
            Assert.False(string.IsNullOrWhiteSpace(reason));
            var path = Path.Combine(Root, rel);
            Assert.True(File.Exists(path), rel + " no longer exists");
            Assert.Contains(Calls(File.ReadAllText(path)), a => !HasNextStep(a));
        }
    }

    [Fact]
    public void The_scanner_reads_a_call_with_nested_commas_and_quotes()
    {
        var call = Calls("""<partial model='new KEmptyVm(L["A,B"].Value, string.Format(x, 1), "/go", L["Go"].Value)' />""").Single();
        Assert.Equal(4, call.Count);
        Assert.Equal("\"/go\"", call[2]);
        Assert.False(HasNextStep(Calls("new KEmptyVm(L[\"X\"].Value, null, null, null)").Single()));
    }

    [Theory]
    [InlineData("Features/Events/Views/Signups/Index.cshtml", "/events")]
    [InlineData("Features/BearHunt/Views/BearHunt/Index.cshtml", "/events")]
    [InlineData("Features/History/Views/Watchlist/Index.cshtml", "/search")]
    public void The_spec_pages_point_at_their_next_step(string rel, string href)
    {
        var text = File.ReadAllText(Path.Combine(Root, rel));
        Assert.Contains(Calls(text), a => a.Count > 2 && a[2] == $"\"{href}\"");
    }
}
