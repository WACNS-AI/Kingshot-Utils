using System.Globalization;
using Kingshot_Utils.Features.Alliances;
using Kingshot_Utils.Features.Alliances.Roster;
using Kingshot_Utils.Localization;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Tests.Alliances;

/// <summary>The copied roster summary and the alliance change sentences, built from the real resource files in English and Arabic.</summary>
public class RosterSummaryTests
{
    private static readonly IStringLocalizer L = new ResourceManagerStringLocalizerFactory(
        Options.Create(new LocalizationOptions { ResourcesPath = "Resources" }),
        NullLoggerFactory.Instance
    ).Create(typeof(SharedResource));

    private static AllianceMemberVm M(string id, string? name, long? power) => new(id, name, power, 25, 1, 5, "R5", null);

    private static AllianceDetailsVm Alliance(params AllianceMemberVm[] roster) =>
        new()
        {
            Kid = 1241,
            Tag = "NAM",
            Name = "Nameless",
            Power = 4_100_000_000,
            Roster = roster,
        };

    private static T InCulture<T>(string name, Func<T> run)
    {
        var old = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo(name);
        try
        {
            return run();
        }
        finally
        {
            (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = old;
        }
    }

    [Fact]
    public void The_summary_has_the_header_totals_top_members_quiet_count_and_the_link()
    {
        var roster = new[] { M("1", "Ann", 100_000_000), M("2", "Bob", 300_000_000), M("3", "Cy", 200_000_000), M("4", null, 900_000_000) };
        var text = InCulture("en", () => RosterSummary.Build(L, Alliance(roster), roster, 98, 2, 6, "https://example.test/alliances/1241/NAM?sort=kills&dir=desc"));
        var lines = text.Split('\n');
        Assert.Equal("[NAM] Nameless · Kingdom 1241", lines[0]);
        Assert.Contains("98 members", lines[1]);
        Assert.Contains("4.1", lines[1]);
        Assert.Equal("Top 2 by power:", lines[2]);
        Assert.StartsWith("1. Bob", lines[3]);
        Assert.StartsWith("2. Cy", lines[4]);
        Assert.Equal("Quiet members: 6", lines[5]);
        Assert.Equal("https://example.test/alliances/1241/NAM?sort=kills&dir=desc", lines[6]);
    }

    [Fact]
    public void Without_the_quiet_permission_the_quiet_line_is_not_there_and_nameless_rows_are_skipped()
    {
        var roster = new[] { M("1", "Ann", 100), M("2", null, 900) };
        var text = InCulture("en", () => RosterSummary.Build(L, Alliance(roster), roster, 2, 5, null, "x"));
        Assert.DoesNotContain("Quiet", text);
        Assert.DoesNotContain("900", text);
    }

    [Fact]
    public void The_arabic_summary_is_words_not_keys()
    {
        var roster = new[] { M("1", "Ann", 100) };
        var text = InCulture("ar", () => RosterSummary.Build(L, Alliance(roster), roster, 1, 5, 1, "x"));
        Assert.DoesNotContain("Alliances.Summary", text);
        Assert.Contains("المملكة", text);
    }

    [Fact]
    public void Alliance_change_sentences_read_in_both_languages_and_use_the_member_name()
    {
        var joined = new Kingshot_Utils.Features.Intel.Changes.ChangeEventVm(1, "alliance", 5, 9, Kingshot_Utils.Features.Intel.Changes.ChangeKinds.MemberJoined, new DateOnly(2026, 12, 3), null, null, null, null, 0, 1241);
        Assert.Contains("Ann joined", InCulture("en", () => AllianceChangeText.Sentence(L, joined, "Ann")));
        Assert.Contains("A member joined", InCulture("en", () => AllianceChangeText.Sentence(L, joined, null)));
        var ar = InCulture("ar", () => AllianceChangeText.Sentence(L, joined, "Ann"));
        Assert.Contains("انضم", ar);
        Assert.DoesNotContain("Alliances.Changes", ar);
    }

    [Fact]
    public void A_change_kind_without_a_sentence_reads_as_empty_so_the_row_is_left_out()
    {
        var other = new Kingshot_Utils.Features.Intel.Changes.ChangeEventVm(1, "alliance", 5, 0, "something_new", new DateOnly(2026, 12, 3), null, null, null, null, 0, 1241);
        Assert.Equal("", AllianceChangeText.Sentence(L, other, null));
    }

    [Fact]
    public void The_tab_registry_falls_back_to_the_roster_and_maps_the_old_history_fold()
    {
        Assert.Equal(AllianceTabs.Roster, AllianceTabs.Parse(null));
        Assert.Equal(AllianceTabs.Roster, AllianceTabs.Parse("nonsense"));
        Assert.Equal(AllianceTabs.Quiet, AllianceTabs.Parse("QUIET"));
        Assert.Equal(AllianceTabs.History, AllianceTabs.Parse(null, "history"));
        Assert.Equal(["roster", "changes", "quiet", "growth", "history"], AllianceTabs.All.Select(t => t.Key));
        Assert.All(AllianceTabs.All.Skip(1), t => Assert.NotNull(t.GateKey));
    }

    [Fact]
    public void New_needs_a_known_first_observation_inside_the_window()
    {
        var start = new DateOnly(2026, 12, 1);
        Assert.True(AllianceToolService.IsNewPlayer(true, new DateOnly(2026, 12, 5), start));
        Assert.False(AllianceToolService.IsNewPlayer(true, new DateOnly(2026, 11, 1), start)); // established player returning after a gap
        Assert.False(AllianceToolService.IsNewPlayer(true, null, start)); // unknown or the read failed
        Assert.False(AllianceToolService.IsNewPlayer(false, new DateOnly(2026, 12, 5), start));
    }

    [Fact]
    public void Tab_links_keep_the_roster_filters_and_sort()
    {
        var q = RosterQuery.Default with { Sort = RosterQuery.Default.Sort, Descending = !RosterQuery.Default.Descending };
        var qs = q.QueryString(true, ("tab", "quiet"));
        Assert.StartsWith("?tab=quiet&", qs);
        Assert.Contains("dir=", qs);
    }

    [Fact]
    public void The_change_chips_ask_for_the_right_event_kinds()
    {
        Assert.Null(AllianceToolService.KindsOf("all"));
        Assert.Equal(["member_joined", "member_left"], AllianceToolService.KindsOf("members"));
        Assert.Equal(["member_promoted", "member_demoted"], AllianceToolService.KindsOf("ranks"));
        Assert.Equal(["power_swing"], AllianceToolService.KindsOf("power"));
        Assert.Equal("all", AllianceToolService.ChipOf("junk"));
    }
}
