using System.Globalization;
using System.Text.Json;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Tests.Settings;

namespace Kingshot_Utils.Tests.Events;

/// <summary>The hour picker's mapping from the viewer's local day to the UTC hours the form stores, and the preset chips (no database).</summary>
public class AvailabilityGridTests
{
    private static DateTime Utc(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    private static TimeZoneInfo Zone(string id) => TimeZoneInfo.FindSystemTimeZoneById(id);

    [Fact]
    public void In_utc_the_cells_are_the_event_date_hour_by_hour()
    {
        var cells = AvailabilityGrid.Cells(Utc(2026, 11, 17, 13), TimeZoneInfo.Utc);
        Assert.Equal(24, cells.Count);
        Assert.Equal(Enumerable.Range(0, 24), cells.Select(c => c.UtcHour));
        Assert.Equal("2026-11-17T00:00:00Z", cells[0].InstantIso);
        Assert.Equal("2026-11-17T23:00:00Z", cells[23].InstantIso);
        Assert.Equal(("05", "05Z"), (cells[5].Local, cells[5].Utc));
    }

    [Fact]
    public void A_zone_ahead_of_utc_starts_at_its_own_midnight_of_the_events_local_date()
    {
        // 21:00 UTC on 17 Nov is 00:00 on the 18th in UTC+3, so the grid is the 18th, starting at 21:00 UTC on the 17th.
        var cells = AvailabilityGrid.Cells(Utc(2026, 11, 17, 21), Zone("Europe/Istanbul"));
        Assert.Equal("2026-11-17T21:00:00Z", cells[0].InstantIso);
        Assert.Equal(21, cells[0].UtcHour);
        Assert.Equal("00", cells[0].Local);
        Assert.Equal(("23", 20), (cells[23].Local, cells[23].UtcHour));
        Assert.Equal(24, cells.Select(c => c.UtcHour).Distinct().Count());
    }

    [Fact]
    public void A_half_hour_zone_sets_the_utc_hour_that_contains_the_cells_start()
    {
        // India: local midnight on the 18th is 18:30 UTC on the 17th; that cell sets UTC hour 18.
        var cells = AvailabilityGrid.Cells(Utc(2026, 11, 17, 20), Zone("Asia/Kolkata"));
        Assert.Equal("2026-11-17T18:30:00Z", cells[0].InstantIso);
        Assert.Equal(18, cells[0].UtcHour);
        Assert.Equal("00", cells[0].Local);
        Assert.Equal(24, cells.Select(c => c.UtcHour).Distinct().Count());
    }

    [Fact]
    public void A_day_with_a_clock_change_still_has_24_distinct_utc_hours()
    {
        // Europe/Berlin ends summer time on 2026-10-25: the local day is 25 hours long, the grid shows its first 24.
        var back = AvailabilityGrid.Cells(Utc(2026, 10, 25, 12), Zone("Europe/Berlin"));
        Assert.Equal("2026-10-24T22:00:00Z", back[0].InstantIso);
        Assert.Equal(24, back.Select(c => c.UtcHour).Distinct().Count());
        var forward = AvailabilityGrid.Cells(Utc(2026, 3, 29, 12), Zone("Europe/Berlin"));
        Assert.Equal("2026-03-28T23:00:00Z", forward[0].InstantIso);
        Assert.Equal(24, forward.Select(c => c.UtcHour).Distinct().Count());
    }

    [Fact]
    public void Blocks_group_the_cells_and_name_their_span_in_local_time()
    {
        var cells = AvailabilityGrid.Cells(Utc(2026, 11, 17, 21), Zone("Europe/Istanbul"));
        var blocks = AvailabilityGrid.Blocks(cells, 4);
        Assert.Equal(6, blocks.Count);
        Assert.All(blocks, b => Assert.Equal(4, b.Cells.Count));
        Assert.Equal(["00-04", "04-08", "08-12", "12-16", "16-20", "20-00"], blocks.Select(b => b.Label));
        Assert.Equal(2, AvailabilityGrid.Blocks(cells, 12).Count);
        // A size that does not divide the day falls back to 4.
        Assert.Equal(6, AvailabilityGrid.Blocks(cells, 5).Count);
    }

    [Fact]
    public void A_preset_sets_the_cells_whose_local_hour_it_names_in_every_zone()
    {
        var evening = new AvailabilityPreset("evening", 18, 23, new Dictionary<string, string> { ["en"] = "Evening" });
        var utc = AvailabilityGrid.UtcHoursOf(evening, AvailabilityGrid.Cells(Utc(2026, 11, 17, 12), TimeZoneInfo.Utc));
        Assert.Equal([18, 19, 20, 21, 22], utc);
        // In UTC+3 the same local evening is 15:00 to 19:59 UTC.
        var plus3 = AvailabilityGrid.UtcHoursOf(evening, AvailabilityGrid.Cells(Utc(2026, 11, 17, 12), Zone("Europe/Istanbul")));
        Assert.Equal([15, 16, 17, 18, 19], plus3.OrderBy(h => h));
        // India: local 18:00 starts at 12:30 UTC, which sets UTC hour 12.
        var india = AvailabilityGrid.UtcHoursOf(evening, AvailabilityGrid.Cells(Utc(2026, 11, 17, 12), Zone("Asia/Kolkata")));
        Assert.Equal([12, 13, 14, 15, 16], india.OrderBy(h => h));
    }

    [Fact]
    public void Summary_joins_neighbouring_cells_into_spans_in_local_time()
    {
        var cells = AvailabilityGrid.Cells(Utc(2026, 11, 17, 12), TimeZoneInfo.Utc);
        Assert.Equal("18-23", AvailabilityGrid.Summarize([18, 19, 20, 21, 22], cells));
        Assert.Equal("02-04, 18-19", AvailabilityGrid.Summarize([18, 2, 3], cells));
        Assert.Equal("", AvailabilityGrid.Summarize([], cells));
        Assert.Equal("00-00", AvailabilityGrid.Summarize(Enumerable.Range(0, 24), cells));
    }

    [Fact]
    public void The_five_default_presets_parse_and_wrap_past_midnight()
    {
        Assert.True(EventSettings.TryParsePresets(EventSettings.DefaultPresets(), out var presets));
        Assert.Equal(["morning", "afternoon", "evening", "night", "allday"], presets.Select(p => p.Id));
        Assert.Equal([23, 0, 1, 2, 3, 4, 5], presets[3].LocalHours());
        Assert.Equal(24, presets[4].LocalHours().Count);
        Assert.Equal("Morning 06-12", presets[0].Label(CultureInfo.GetCultureInfo("en")));
        Assert.Equal("الصباح 06-12", presets[0].Label(CultureInfo.GetCultureInfo("ar")));
        Assert.Equal("Night 23-06", presets[3].Label(CultureInfo.GetCultureInfo("fr")));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""[{"id":"a","start":6,"end":6,"labels":{"en":"x"}}]""")]
    [InlineData("""[{"id":"a","start":24,"end":3,"labels":{"en":"x"}}]""")]
    [InlineData("""[{"id":"a","start":1,"end":3,"labels":{"ar":"x"}}]""")]
    [InlineData("""[{"id":"a","start":1,"end":3,"labels":{"en":"x"}},{"id":"a","start":4,"end":5,"labels":{"en":"y"}}]""")]
    [InlineData("""[{"id":"","start":1,"end":3,"labels":{"en":"x"}}]""")]
    [InlineData("""[{"start":1,"end":3,"labels":{"en":"x"}}]""")]
    [InlineData("""[{"id":"a","start":"6","end":9,"labels":{"en":"x"}}]""")]
    [InlineData("""[{"id":"a","start":6,"end":null,"labels":{"en":"x"}}]""")]
    public void A_malformed_preset_list_is_refused(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.False(EventSettings.TryParsePresets(doc.RootElement, out _));
    }

    [Fact]
    public void The_sign_up_settings_are_sound_in_the_catalog()
    {
        Assert.Empty(SettingsCatalogTests.Problems(EventSettings.Definitions.ToList()));
        // The sign-up keys (S7-d) and S2-2's schedule and game keys share this class; each key sits in its own group.
        Assert.All(EventSettings.Definitions, d => Assert.StartsWith(d.Group + ".", d.Key));
        Assert.Contains(EventSettings.Definitions, d => d.Key.StartsWith("events.", StringComparison.Ordinal));
        // Every group size the admin may pick divides the day.
        Assert.All(EventSettings.GroupHourChoices, c => Assert.Equal(0, 24 % int.Parse(c, CultureInfo.InvariantCulture)));
    }
}
