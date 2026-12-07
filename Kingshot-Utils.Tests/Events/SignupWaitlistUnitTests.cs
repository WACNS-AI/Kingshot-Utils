using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Features.Events.Controllers;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Features;

namespace Kingshot_Utils.Tests.Events;

/// <summary>Waitlist rules that need no database: promotion order, settings, the form, the CSV, the SQL guard and the migration.</summary>
public class SignupWaitlistUnitTests
{
    private static string Source(params string[] parts) => Path.Combine([SiteCssTests.RepoRoot(), "Kingshot-Utils", .. parts]);

    [Fact]
    public void Promotion_order_follows_the_setting()
    {
        Assert.Equal("waitlisted_utc, id", SignupService.PromotionOrderSql(EventSettings.OrderFirstCome));
        Assert.Equal("power IS NULL, power DESC, waitlisted_utc, id", SignupService.PromotionOrderSql(EventSettings.OrderStrongest));
        // An unknown value never reaches SQL: it falls back to the safe order.
        Assert.Equal("waitlisted_utc, id", SignupService.PromotionOrderSql("1; DROP TABLE x"));
    }

    [Fact]
    public void Waitlist_settings_have_the_spec_defaults()
    {
        var defs = EventSettings.Definitions.ToDictionary(d => d.Key);
        Assert.Equal("first_come", defs["events.waitlist_order"].Default);
        Assert.Equal(true, defs["events.waitlist_promote_until_start"].Default);
        var sweep = defs["events.waitlist_sweep_minutes"];
        Assert.Equal(5, sweep.Default);
        Assert.Equal((1, 60), ((int)sweep.Min!, (int)sweep.Max!));
        Assert.Equal(["first_come", "strongest"], defs["events.waitlist_order"].Allowed);
    }

    [Fact]
    public void The_type_form_validates_the_waitlist_size_and_carries_both_fields()
    {
        var cultures = new[] { System.Globalization.CultureInfo.GetCultureInfo("en") };
        EventTypeForm Form(int? max)
        {
            var f = EventTypeForm.New();
            f.Slug = "x";
            f.Name["en"] = "X";
            f.WaitlistMax = max;
            f.WaitlistEnabled = false;
            return f;
        }

        var (type, errors) = AdminEventTypesController.Validate(0, Form(0), cultures);
        Assert.Empty(errors);
        Assert.False(type!.WaitlistEnabled);
        Assert.Equal(0, type.WaitlistMax);
        Assert.Contains("WaitlistMax", AdminEventTypesController.Validate(0, Form(501), cultures).Errors);
        Assert.Contains("WaitlistMax", AdminEventTypesController.Validate(0, Form(-1), cultures).Errors);
        Assert.Contains("WaitlistMax", AdminEventTypesController.Validate(0, Form(null), cultures).Errors);
        var defaults = EventTypeForm.New();
        Assert.True(defaults.WaitlistEnabled);
        Assert.Equal(20, defaults.WaitlistMax);
    }

    [Fact]
    public void A_type_takes_a_waitlist_only_with_a_cap_and_the_switch_on()
    {
        var type = new EventType(1, "x", new Dictionary<string, string>(), new Dictionary<string, string>(), true, 1, false, 1, 1, 5, 10, 0, 60, false, false, false, 10, false, 10, false, null);
        Assert.True(type.WaitlistOn);
        Assert.False((type with { MaxSignups = 0 }).WaitlistOn);
        Assert.False((type with { WaitlistEnabled = false }).WaitlistOn);
    }

    [Fact]
    public void The_csv_has_a_state_column_last()
    {
        var now = new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc);
        Signup Row(string id, SignupState state) =>
            new(1, 1, id, "N", 1, null, 5, true, null, null, null, null, null, "self", null, now, now, null, state);
        var csv = SignupReports.Csv([Row("1", SignupState.In), Row("2", SignupState.Waitlist)], ["id", "state"]);
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.EndsWith(",in", lines[1]);
        Assert.EndsWith(",waitlist", lines[2]);
    }

    /// <summary>
    /// Every query on <c>event_signups</c> in Features/Events and Features/BearHunt says which state it reads: a <c>state</c>
    /// condition, or the marker <c>/* both states */</c> when it means both. A new query without either fails here, so a waiting
    /// entry cannot leak into a lineup, a count or a report by accident.
    /// </summary>
    [Fact]
    public void Every_query_on_event_signups_names_its_state()
    {
        var offenders = new List<string>();
        foreach (var dir in new[] { Source("Features", "Events"), Source("Features", "BearHunt") })
        foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var code = line.TrimStart();
                if (!line.Contains("event_signups") || code.StartsWith("//") || code.StartsWith("///"))
                    continue;
                var window = string.Join('\n', lines.Skip(Math.Max(0, i - 3)).Take(7));
                if (!Regex.IsMatch(window, @"\bstate\b|both states", RegexOptions.IgnoreCase) && !Regex.IsMatch(window, @"\bs\.state\b"))
                    offenders.Add($"{Path.GetFileName(file)}:{i + 1}");
            }
        }

        Assert.True(offenders.Count == 0, "Queries on event_signups with no state condition: " + string.Join(", ", offenders));
    }

    [Fact]
    public void The_migration_adds_the_state_column_and_the_type_fields()
    {
        var sql = File.ReadAllText(Source("Data", "Migrations", "0084_signup_waitlist.sql"));
        Assert.Contains("state ENUM('in','waitlist') NOT NULL DEFAULT 'in'", sql);
        Assert.Contains("waitlisted_utc DATETIME(6) NULL", sql);
        Assert.Contains("promoted_utc DATETIME(6) NULL", sql);
        Assert.Contains("ix_event_signups_wait (event_id, state, waitlisted_utc, id)", sql);
        Assert.Contains("waitlist_enabled BOOLEAN NOT NULL DEFAULT TRUE", sql);
        Assert.Contains("waitlist_max INT NOT NULL DEFAULT 20", sql);
    }
}
