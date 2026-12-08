using Kingshot_Utils.Features.Intel.Changes;
using Kingshot_Utils.Jobs;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Intel;

public class ChangeSettingsTests
{
    [Fact]
    public void The_defaults_are_the_ones_the_spec_names()
    {
        var o = ChangeOptions.From(new Insights.TestSettings());
        Assert.True(o.Enabled);
        Assert.Equal((30, 2000, 7, 5m, 300_000L), (o.JobMinutes, o.BatchRows, o.MaxGapDays, o.PowerPct, o.PowerMin));
        Assert.Equal((10m, 100_000L, 3m, 5_000_000L), (o.KillsPct, o.KillsMin, o.AlliancePowerPct, o.AlliancePowerMin));
        Assert.Equal((30, 400, 5, 50), (o.AllianceWindowDays, o.KeepDays, o.OverlapMinutes, o.MaxChunksPerTick));
        Assert.Equal(3, o.Anomaly.MaxGapDays); // from insights.anomaly_max_gap_days
    }

    [Fact]
    public void Every_change_setting_is_in_the_catalog_under_one_group_with_a_key_per_property()
    {
        var keys = typeof(ChangeSettings).GetFields().Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(SettingKey<>)).Select(f => ((dynamic)f.GetValue(null)!).Key).Cast<string>().ToList();
        Assert.Equal(14, keys.Count);
        foreach (var key in keys)
        {
            var def = SettingsCatalog.Find(key);
            Assert.Equal(ChangeSettings.Group, def.Group);
            Assert.StartsWith("changes.", key, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_job_is_listed_for_the_admin_jobs_panel()
    {
        Assert.Contains(JobNames.ChangeDetection, JobNames.All);
        Assert.Equal("change-detection", JobNames.ChangeDetection);
    }
}
