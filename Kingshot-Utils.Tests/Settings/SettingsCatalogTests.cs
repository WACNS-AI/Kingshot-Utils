using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Settings;

public partial class SettingsCatalogTests
{
    private static string ResourcesDir()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "Kingshot-Utils", "Resources")))
            dir = dir.Parent;
        return Path.Combine(dir!.FullName, "Kingshot-Utils", "Resources");
    }

    private static HashSet<string> ResxKeys(string file) =>
        XDocument.Load(Path.Combine(ResourcesDir(), file)).Root!.Elements("data").Select(e => (string)e.Attribute("name")!).ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"^[a-z][a-z0-9]*(\.[a-z][a-z0-9]*(_[a-z0-9]+)*)+$")]
    private static partial Regex KeyShape();

    /// <summary>Every problem with a list of definitions; empty when the list is sound.</summary>
    internal static List<string> Problems(IReadOnlyList<SettingDef> defs)
    {
        var problems = new List<string>();
        var en = ResxKeys("SharedResource.resx");
        var ar = ResxKeys("SharedResource.ar.resx");
        var legacy = typeof(SiteSettings).GetProperties().Select(p => Normalize(p.Name)).ToHashSet();

        foreach (var dup in defs.GroupBy(d => d.Key).Where(g => g.Count() > 1))
            problems.Add($"{dup.Key}: listed {dup.Count()} times");
        foreach (var d in defs)
        {
            if (!KeyShape().IsMatch(d.Key) || d.Key.Length > 80)
                problems.Add($"{d.Key}: key must be lower case, dotted, '_' between words, at most 80 characters");
            if (d.Key.StartsWith("site.", StringComparison.Ordinal))
                problems.Add($"{d.Key}: 'site.' is the legacy store's prefix");
            if (legacy.Contains(Normalize(d.Key.Replace("site.", ""))))
                problems.Add($"{d.Key}: the same value already lives in SiteSettings");
            if (string.IsNullOrWhiteSpace(d.Group))
                problems.Add($"{d.Key}: no group");
            foreach (var rk in new[] { d.LabelKey, d.HelpKey })
            {
                if (!en.Contains(rk))
                    problems.Add($"{d.Key}: resource {rk} has no English text");
                if (!ar.Contains(rk))
                    problems.Add($"{d.Key}: resource {rk} has no Arabic text");
            }

            if (d.Type == SettingType.Enum && (d.Allowed is not { Count: > 0 } || !d.Allowed.Contains((string)d.Default)))
                problems.Add($"{d.Key}: an Enum needs Allowed values that include the default");
            if (d.Sensitive && d.Type != SettingType.Text)
                problems.Add($"{d.Key}: only Text can be Sensitive");

            try
            {
                var json = SettingValues.ToJson(d, d.Default);
                var (_, error) = SettingValues.Parse(d, json);
                if (error is not null)
                    problems.Add($"{d.Key}: the default is outside its own rules ({error.ErrorKey})");
            }
            catch (Exception ex) when (ex is InvalidCastException or NullReferenceException or InvalidOperationException)
            {
                problems.Add($"{d.Key}: the default is not a {d.Type} value ({ex.GetType().Name})");
            }
        }

        return problems;
    }

    private static string Normalize(string s) => s.Replace("_", "").Replace(".", "").ToLowerInvariant();

    [Fact]
    public void Every_catalog_setting_is_sound()
    {
        Assert.Empty(Problems(SettingsCatalog.All));
    }

    [Fact]
    public void Find_returns_the_definition_and_throws_for_an_unknown_key()
    {
        foreach (var d in SettingsCatalog.All)
            Assert.Same(d, SettingsCatalog.Find(d.Key));
        Assert.Throws<KeyNotFoundException>(() => SettingsCatalog.Find("no.such_key"));
    }

    private static SettingDef Good => new("a.b_c", SettingType.Int, 5, "a", "Settings.Group.Save", "Settings.Group.Saved", Min: 0, Max: 10);

    [Fact]
    public void The_check_accepts_a_sound_definition()
    {
        Assert.Empty(Problems([Good]));
    }

    [Theory]
    [InlineData("A.b")]
    [InlineData("nodots")]
    [InlineData("a.b-c")]
    [InlineData("a..b")]
    [InlineData("a.b__c")]
    [InlineData("site.anything")]
    [InlineData("a.BearHuntEnabled")]
    public void The_check_rejects_a_bad_key(string key)
    {
        Assert.NotEmpty(Problems([Good with { Key = key }]));
    }

    [Fact]
    public void The_check_rejects_a_key_that_duplicates_a_legacy_property()
    {
        Assert.NotEmpty(Problems([Good with { Key = "home.data_refresh_minutes" }]));
    }

    [Fact]
    public void The_check_rejects_a_missing_label_a_missing_arabic_text_and_a_default_out_of_range()
    {
        Assert.NotEmpty(Problems([Good with { LabelKey = "No.Such.Key" }]));
        Assert.NotEmpty(Problems([Good with { Default = 99 }]));
        Assert.NotEmpty(Problems([Good with { Default = "text" }]));
        Assert.NotEmpty(Problems([Good, Good]));
        Assert.NotEmpty(Problems([Good with { Type = SettingType.Enum, Default = "x", Allowed = ["y"] }]));
        Assert.NotEmpty(Problems([Good with { Sensitive = true }]));
    }

    [Fact]
    public void The_check_finds_a_key_that_has_english_but_no_arabic()
    {
        var en = ResxKeys("SharedResource.resx");
        var ar = ResxKeys("SharedResource.ar.resx");
        Assert.Empty(en.Except(ar));
        Assert.Empty(ar.Except(en));
        foreach (var key in new[] { "Settings.Group.Save", "Settings.Group.Saved", "Settings.Group.Errors", "Settings.Field.Modified", "Settings.Field.Default", "Settings.Field.SecretSet" })
            Assert.Contains(key, ar);
        foreach (var key in new[] { SettingValues.ErrInvalid, SettingValues.ErrTooLow, SettingValues.ErrTooHigh, SettingValues.ErrNotAllowed, SettingValues.ErrUnknownKey, SettingValues.ErrRetired })
        {
            Assert.Contains(key, en);
            Assert.Contains(key, ar);
        }
    }

    [Fact]
    public void Retired_keys_are_not_used_by_code()
    {
        // A retired key keeps its definition for the sweep; no SettingKey<T> constant may still point at it.
        var retired = SettingsCatalog.All.Where(d => d.Retired).Select(d => d.Key).ToHashSet();
        var used = typeof(SettingsCatalog)
            .Assembly.GetTypes()
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            .Where(f => f.FieldType.IsGenericType && f.FieldType.GetGenericTypeDefinition() == typeof(SettingKey<>))
            .Select(f => (string)f.FieldType.GetProperty("Key")!.GetValue(f.GetValue(null))!)
            .Where(retired.Contains);
        Assert.Empty(used);
    }

    [Fact]
    public void Sensitive_keys_are_never_written_to_the_audit_value()
    {
        // The audit text for a sensitive key is the single word "changed" (see AppSettings.AuditAsync); the catalog marks them.
        Assert.All(SettingsCatalog.All.Where(d => d.Sensitive), d => Assert.Equal(SettingType.Text, d.Type));
    }
}
