using System.Text.Json;
using Kingshot_Utils.Data;
using Kingshot_Utils.DomainEvents;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace Kingshot_Utils.Tests.Settings;

public class AppSettingsTests
{
    private static readonly SettingKey<int> Points = new("test.min_points");
    private static readonly SettingKey<bool> Flag = new("test.flag");
    private static readonly SettingKey<string> Mode = new("test.mode");
    private static readonly SettingKey<IReadOnlyList<string>> Words = new("test.words");
    private static readonly SettingKey<IReadOnlyList<int>> Numbers = new("test.numbers");
    private static readonly SettingKey<TimeOnly> Daily = new("test.daily");
    private static readonly SettingKey<decimal> Ratio = new("test.ratio");
    private static readonly SettingKey<string> Secret = new("test.secret");
    private static readonly SettingKey<int> Old = new("test.old");

    private static readonly SettingDef[] Defs =
    [
        new("test.min_points", SettingType.Int, 100, "test", "L.Points", "H.Points", Min: 10, Max: 1000, Unit: "points"),
        new("test.flag", SettingType.Bool, true, "test", "L.Flag", "H.Flag"),
        new("test.mode", SettingType.Enum, "fast", "test", "L.Mode", "H.Mode", Allowed: ["fast", "slow"]),
        new("test.words", SettingType.TextList, new[] { "a" }, "test", "L.Words", "H.Words", Max: 3),
        new("test.numbers", SettingType.IntList, new[] { 1, 2 }, "test", "L.Numbers", "H.Numbers", Min: 0, Max: 9),
        new("test.daily", SettingType.TimeOfDay, new TimeOnly(6, 30), "test", "L.Daily", "H.Daily"),
        new("test.ratio", SettingType.Decimal, 1.5m, "test", "L.Ratio", "H.Ratio", Min: 0, Max: 5, Validate: v => (decimal)v == 3m ? "Settings.Error.Invalid" : null),
        new("test.secret", SettingType.Text, "", "test", "L.Secret", "H.Secret", Sensitive: true),
        new("other.thing", SettingType.Int, 1, "other", "L.Thing", "H.Thing"),
        new("test.old", SettingType.Int, 5, "test", "L.Old", "H.Old", Retired: true),
    ];

    private sealed class Capture : IDomainEventPublisher
    {
        public List<SettingChanged> Changes { get; } = [];

        public Task PublishAsync<T>(T e, CancellationToken ct = default)
            where T : IDomainEvent
        {
            if (e is SettingChanged c)
                Changes.Add(c);
            return Task.CompletedTask;
        }
    }

    private sealed record Rig(SiteFactory Factory, AppSettings Settings, Capture Events, FakeTimeProvider Clock, IMySqlDb Db) : IDisposable
    {
        public void Dispose() => Factory.Dispose();

        public AppSettings Node() => new(Db, Events, Factory.Services.GetRequiredService<ISecretProtector>(), Defs, Clock);
    }

    private static Rig Create()
    {
        var f = new SiteFactory().WithPlansPageAtDefault();
        var db = f.Services.GetRequiredService<IMySqlDb>();
        var events = new Capture();
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        var settings = new AppSettings(db, events, f.Services.GetRequiredService<ISecretProtector>(), Defs, clock);
        return new Rig(f, settings, events, clock, db);
    }

    private static string Json(object v) => JsonSerializer.Serialize(v);

    [Fact]
    public async Task Without_a_row_the_default_applies()
    {
        using var r = Create();
        Assert.Equal(100, await r.Settings.GetAsync(Points));
        Assert.True(await r.Settings.GetAsync(Flag));
        Assert.Equal(new TimeOnly(6, 30), await r.Settings.GetAsync(Daily));
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
    }

    [Fact]
    public async Task Every_type_round_trips_through_a_second_node()
    {
        using var r = Create();
        Assert.True((await r.Settings.SetAsync("test.min_points", "250", "owner")).Ok);
        Assert.True((await r.Settings.SetAsync("test.flag", "false", "owner")).Ok);
        Assert.True((await r.Settings.SetAsync("test.mode", "\"slow\"", "owner")).Ok);
        Assert.True((await r.Settings.SetAsync("test.words", "[\"x\",\"y\"]", "owner")).Ok);
        Assert.True((await r.Settings.SetAsync("test.numbers", "[3,4,5]", "owner")).Ok);
        Assert.True((await r.Settings.SetAsync("test.daily", "\"21:05\"", "owner")).Ok);
        Assert.True((await r.Settings.SetAsync("test.ratio", "2.25", "owner")).Ok);

        var other = r.Node();
        Assert.Equal(250, await other.GetAsync(Points));
        Assert.False(await other.GetAsync(Flag));
        Assert.Equal("slow", await other.GetAsync(Mode));
        Assert.Equal(["x", "y"], await other.GetAsync(Words));
        Assert.Equal([3, 4, 5], await other.GetAsync(Numbers));
        Assert.Equal(new TimeOnly(21, 5), await other.GetAsync(Daily));
        Assert.Equal(2.25m, await other.GetAsync(Ratio));
    }

    [Fact]
    public async Task A_second_node_sees_a_change_after_the_cache_expires()
    {
        using var r = Create();
        var other = r.Node();
        Assert.Equal(100, await other.GetAsync(Points));
        await r.Settings.SetAsync("test.min_points", "300", "owner");
        Assert.Equal(100, await other.GetAsync(Points));
        r.Clock.Advance(AppSettings.CacheLifetime);
        Assert.Equal(300, await other.GetAsync(Points));
    }

    [Theory]
    [InlineData("test.min_points", "5")]
    [InlineData("test.min_points", "5000")]
    [InlineData("test.min_points", "1.5")]
    [InlineData("test.min_points", "\"ten\"")]
    [InlineData("test.min_points", "not json")]
    [InlineData("test.flag", "1")]
    [InlineData("test.mode", "\"medium\"")]
    [InlineData("test.words", "[\"a\",\"b\",\"c\",\"d\"]")]
    [InlineData("test.numbers", "[1,10]")]
    [InlineData("test.daily", "\"25:00\"")]
    [InlineData("test.ratio", "3")]
    [InlineData("test.ratio", "9")]
    [InlineData("test.missing", "1")]
    public async Task An_invalid_value_is_refused_and_nothing_is_written(string key, string json)
    {
        using var r = Create();
        var result = await r.Settings.SetAsync(key, json, "owner");
        Assert.False(result.Ok);
        Assert.StartsWith("Settings.Error.", result.ErrorKey);
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
        Assert.Empty(r.Events.Changes);
    }

    [Fact]
    public async Task The_range_error_names_the_limit()
    {
        using var r = Create();
        var low = await r.Settings.SetAsync("test.min_points", "5", "owner");
        Assert.Equal("Settings.Error.TooLow", low.ErrorKey);
        Assert.Equal(["10"], low.ErrorArgs);
        Assert.Equal("Settings.Error.TooHigh", (await r.Settings.SetAsync("test.min_points", "5000", "owner")).ErrorKey);
    }

    [Fact]
    public async Task A_batch_with_one_bad_field_saves_nothing_and_reports_every_error()
    {
        using var r = Create();
        var result = await r.Settings.SetManyAsync(
            new Dictionary<string, string> { ["test.min_points"] = "500", ["test.mode"] = "\"medium\"", ["test.flag"] = "false", ["test.ratio"] = "99" },
            "owner"
        );
        Assert.False(result.Ok);
        Assert.Equal(["test.mode", "test.ratio"], result.Errors.Keys.Order());
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
    }

    [Fact]
    public async Task A_batch_saves_only_what_changed_and_a_default_value_leaves_no_row()
    {
        using var r = Create();
        var result = await r.Settings.SetManyAsync(
            new Dictionary<string, string> { ["test.min_points"] = "100", ["test.flag"] = "false", ["test.mode"] = "\"fast\"" },
            "owner"
        );
        Assert.True(result.Ok);
        Assert.Equal(1, result.Saved);
        Assert.Equal(["test.flag"], (await r.Db.QueryAsync<string>("SELECT setting_key FROM app_settings")).ToArray());
    }

    [Fact]
    public async Task Setting_the_default_again_removes_the_override()
    {
        using var r = Create();
        await r.Settings.SetAsync("test.min_points", "400", "owner");
        Assert.Equal(1, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
        await r.Settings.SetAsync("test.min_points", "100", "owner");
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
    }

    [Fact]
    public async Task Reset_deletes_the_row_and_the_default_returns()
    {
        using var r = Create();
        await r.Settings.SetAsync("test.min_points", "400", "owner");
        await r.Settings.ResetAsync("test.min_points", "owner");
        Assert.Equal(100, await r.Settings.GetAsync(Points));
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
    }

    [Fact]
    public async Task A_change_raises_one_event_with_the_old_and_new_effective_values()
    {
        using var r = Create();
        await r.Settings.SetAsync("test.min_points", "400", "owner");
        await r.Settings.SetAsync("test.min_points", "400", "owner"); // no change, no event
        await r.Settings.ResetAsync("test.min_points", "owner");
        await r.Settings.ResetAsync("test.min_points", "owner"); // nothing to reset

        Assert.Equal(2, r.Events.Changes.Count);
        Assert.Equal(("test.min_points", 100, 400), (r.Events.Changes[0].Key, (int)r.Events.Changes[0].Old, (int)r.Events.Changes[0].New));
        Assert.Equal((400, 100), ((int)r.Events.Changes[1].Old, (int)r.Events.Changes[1].New));
    }

    [Fact]
    public async Task The_row_records_who_and_when()
    {
        using var r = Create();
        await r.Settings.SetAsync("test.min_points", "400", "Some Owner");
        var state = (await r.Settings.ListAsync("test", "min_points")).Single();
        Assert.True(state.Modified);
        Assert.Equal("Some Owner", state.UpdatedBy);
        Assert.Equal(400, state.Value);
        Assert.Equal(100, state.Default);
    }

    [Fact]
    public async Task A_sensitive_value_is_stored_encrypted_and_never_listed()
    {
        using var r = Create();
        Assert.True((await r.Settings.SetAsync("test.secret", "\"hunter2-secret\"", "owner")).Ok);

        var stored = await r.Db.ExecuteScalarAsync<string>("SELECT CAST(value_json AS CHAR) FROM app_settings WHERE setting_key = 'test.secret'");
        Assert.DoesNotContain("hunter2", stored);
        Assert.Contains("\"enc\"", stored);

        Assert.Equal("hunter2-secret", await r.Node().GetAsync(Secret));
        var state = (await r.Settings.ListAsync("test", "secret")).Single();
        Assert.Null(state.Value);
        Assert.True(state.HasValue);
    }

    [Fact]
    public async Task The_list_filters_by_group_and_text_and_hides_retired_keys()
    {
        using var r = Create();
        var all = await r.Settings.ListAsync(null, null);
        Assert.DoesNotContain(all, s => s.Def.Key == "test.old");
        Assert.Equal(["other.thing"], (await r.Settings.ListAsync("other", null)).Select(s => s.Def.Key).ToArray());
        Assert.Equal(["test.min_points"], (await r.Settings.ListAsync(null, "MIN_P")).Select(s => s.Def.Key).ToArray());
    }

    [Fact]
    public async Task A_retired_key_refuses_writes_reads_its_default_and_the_sweep_purges_the_row()
    {
        using var r = Create();
        await r.Db.ExecuteAsync("INSERT INTO app_settings (setting_key, value_json, updated_utc) VALUES ('test.old', '9', UTC_TIMESTAMP(6))");
        Assert.Equal("Settings.Error.Retired", (await r.Settings.SetAsync("test.old", "7", "owner")).ErrorKey);
        Assert.Equal(5, await r.Node().GetAsync(Old));

        var sweep = new RetiredSettingsSweep(r.Settings, Defs, Microsoft.Extensions.Logging.Abstractions.NullLogger<RetiredSettingsSweep>.Instance);
        Assert.Equal(1, await sweep.RunAsync(CancellationToken.None));
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
        Assert.Equal(0, await sweep.RunAsync(CancellationToken.None)); // idempotent
    }

    [Fact]
    public async Task A_stored_value_that_no_longer_fits_falls_back_to_the_default()
    {
        using var r = Create();
        await r.Db.ExecuteAsync("INSERT INTO app_settings (setting_key, value_json, updated_utc) VALUES ('test.min_points', '99999', UTC_TIMESTAMP(6)), ('gone.key', '1', UTC_TIMESTAMP(6))");
        Assert.Equal(100, await r.Settings.GetAsync(Points));
    }

    [Fact]
    public async Task Current_never_waits_gives_the_default_first_and_the_stored_value_once_loaded()
    {
        using var r = Create();
        await r.Settings.SetAsync("test.min_points", "400", "owner");
        var other = r.Node();
        Assert.Equal(100, other.Current(Points)); // not loaded yet: the default, and a background load starts
        for (var i = 0; i < 100 && other.Current(Points) != 400; i++)
            await Task.Delay(50);
        Assert.Equal(400, other.Current(Points));
    }

    [Fact]
    public async Task A_key_that_is_not_in_the_catalog_throws_on_read()
    {
        using var r = Create();
        await Assert.ThrowsAsync<KeyNotFoundException>(() => r.Settings.GetAsync(new SettingKey<int>("nope.key")));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => r.Settings.ResetAsync("nope.key", "owner"));
    }

    [Fact]
    public async Task The_group_form_saves_posted_text_all_or_nothing()
    {
        using var r = Create();
        var groups = new SettingsGroupService(r.Settings, Defs);

        var bad = await groups.SaveAsync(
            "test",
            new Dictionary<string, string> { ["test.min_points"] = "abc", ["test.flag"] = "false", ["test.mode"] = "medium" },
            "owner",
            CancellationToken.None
        );
        Assert.False(bad.Ok);
        Assert.Equal(["test.min_points", "test.mode"], bad.Errors.Keys.Order());
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));

        var good = await groups.SaveAsync(
            "test",
            new Dictionary<string, string>
            {
                ["test.min_points"] = "250",
                ["test.words"] = "one\r\ntwo\n\n three ",
                ["test.numbers"] = "1, 2 3",
                ["test.secret"] = "",
                ["test.daily"] = "07:15",
            },
            "owner",
            CancellationToken.None
        );
        Assert.True(good.Ok);
        Assert.Equal(["one", "two", "three"], await r.Settings.GetAsync(Words));
        Assert.Equal([1, 2, 3], await r.Settings.GetAsync(Numbers));
        Assert.Equal(new TimeOnly(7, 15), await r.Settings.GetAsync(Daily));
        Assert.Equal(250, await r.Settings.GetAsync(Points));
    }

    [Fact]
    public async Task The_json_type_round_trips()
    {
        using var f = new SiteFactory().WithPlansPageAtDefault();
        var def = new SettingDef("test.blob", SettingType.Json, JsonDocument.Parse("{\"a\":1}").RootElement.Clone(), "test", "L", "H");
        var s = new AppSettings(f.Services.GetRequiredService<IMySqlDb>(), new Capture(), f.Services.GetRequiredService<ISecretProtector>(), [def]);
        Assert.True((await s.SetAsync("test.blob", "{\"b\":[1,2]}", "owner")).Ok);
        Assert.Equal("{\"b\":[1,2]}", (await s.GetAsync(new SettingKey<JsonElement>("test.blob"))).GetRawText());
        Assert.False((await s.SetAsync("test.blob", "{broken", "owner")).Ok);
    }

    [Fact]
    public async Task The_service_is_registered_and_the_table_exists()
    {
        using var f = new SiteFactory().WithPlansPageAtDefault();
        Assert.IsType<AppSettings>(f.Services.GetRequiredService<ISettings>());
        Assert.Equal(0, await f.Services.GetRequiredService<IMySqlDb>().ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
    }

    [Fact]
    public async Task An_invalid_stored_row_is_deleted_by_reset_and_by_setting_the_default()
    {
        using var r = Create();
        await r.Db.ExecuteAsync("INSERT INTO app_settings (setting_key, value_json, updated_utc) VALUES ('test.min_points', '99999', UTC_TIMESTAMP(6)), ('test.flag', '\"bad\"', UTC_TIMESTAMP(6))");
        Assert.Equal(100, await r.Settings.GetAsync(Points));

        await r.Settings.ResetAsync("test.min_points", "owner");
        Assert.True((await r.Settings.SetAsync("test.flag", "true", "owner")).Ok); // the default: removes the unreadable row
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
    }

    [Fact]
    public async Task An_undecryptable_sensitive_row_is_deleted_by_reset()
    {
        using var r = Create();
        await r.Db.ExecuteAsync("INSERT INTO app_settings (setting_key, value_json, updated_utc) VALUES ('test.secret', '{\"enc\":\"garbage\"}', UTC_TIMESTAMP(6))");
        Assert.Equal("", await r.Settings.GetAsync(Secret));
        await r.Settings.ResetAsync("test.secret", "owner");
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
    }

    [Fact]
    public async Task The_sweep_deletes_an_invalid_retired_row()
    {
        using var r = Create();
        await r.Db.ExecuteAsync("INSERT INTO app_settings (setting_key, value_json, updated_utc) VALUES ('test.old', '\"not a number\"', UTC_TIMESTAMP(6))");
        var sweep = new RetiredSettingsSweep(r.Settings, Defs, Microsoft.Extensions.Logging.Abstractions.NullLogger<RetiredSettingsSweep>.Instance);
        Assert.Equal(1, await sweep.RunAsync(CancellationToken.None));
        Assert.Equal(0, await r.Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM app_settings"));
    }
}
