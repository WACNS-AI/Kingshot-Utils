using System.Text.RegularExpressions;
using System.Xml.Linq;
using Kingshot_Utils.Diagnostics;
using Kingshot_Utils.Features.Privacy;
using Kingshot_Utils.Features.SitePages;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Tests.Infrastructure;

namespace Kingshot_Utils.Tests.Privacy;

/// <summary>
/// The privacy catalog is the list the public page is generated from. These tests keep it honest without a database: every descriptor is well formed and
/// has its words in every language, every cookie and storage key the code uses is in it, and a store the user may clear has the code that clears it.
/// (The schema coverage test, which needs the database, is <see cref="PrivacySchemaCoverageTests"/>.)
/// </summary>
public sealed class PrivacyCatalogTests
{
    private static readonly string[] Parts = ["Name", "What", "Why", "Remove"];

    private static IReadOnlyDictionary<string, string> Resx(string file)
    {
        var doc = XDocument.Load(Path.Combine(RepoPaths.AppRoot(), "Resources", file));
        return doc.Root!.Elements("data").ToDictionary(e => e.Attribute("name")!.Value, e => e.Element("value")?.Value ?? "");
    }

    private static IEnumerable<string> ResxFiles() => Directory.GetFiles(Path.Combine(RepoPaths.AppRoot(), "Resources"), "SharedResource*.resx").Select(Path.GetFileName)!;

    [Fact]
    public void Descriptor_keys_are_unique_and_groups_known()
    {
        Assert.Equal(PrivacyCatalog.All.Count, PrivacyCatalog.All.Select(d => d.Key).Distinct(StringComparer.Ordinal).Count());
        Assert.All(PrivacyCatalog.All, d => Assert.Contains(d.Group, StoreGroups.Order));
        Assert.All(StoreGroups.Order, g => Assert.Contains(PrivacyCatalog.All, d => d.Group == g));
    }

    [Fact]
    public void A_table_is_never_both_personal_and_not_personal()
    {
        var both = PrivacyCatalog.NotPersonal.Select(n => n.Table).Intersect(PrivacyCatalog.Tables).ToList();
        Assert.Empty(both);
        Assert.All(PrivacyCatalog.NotPersonal, n => Assert.False(string.IsNullOrWhiteSpace(n.Reason), n.Table));
    }

    [Fact]
    public void Every_retention_rule_is_valid_and_resolves_against_the_default_settings()
    {
        foreach (var d in PrivacyCatalog.All)
        {
            Assert.True(PrivacyRetention.IsValid(d.RetentionRule), $"{d.Key}: bad retention rule '{d.RetentionRule}'");
            var value = PrivacyRetention.Resolve(d.RetentionRule, new SiteSettings(), _ => 30);
            Assert.NotNull(value);
        }
    }

    [Fact]
    public void Retention_rules_resolve_days_account_and_zero_means_until_removed()
    {
        var site = new SiteSettings();
        Assert.Equal(new RetentionValue("days", 30), PrivacyRetention.Resolve("days:30", site, _ => 0));
        Assert.Equal(new RetentionValue("days", 12), PrivacyRetention.Resolve("key:x", site, _ => 12));
        Assert.Equal(new RetentionValue("forever"), PrivacyRetention.Resolve("key:x", site, _ => 0));
        Assert.Equal(new RetentionValue("account"), PrivacyRetention.Resolve("account", site, _ => 0));
        Assert.Throws<ArgumentException>(() => PrivacyRetention.Resolve("nope", site, _ => 0));
        Assert.False(PrivacyRetention.IsValid("setting:NoSuchProperty"));
        Assert.False(PrivacyRetention.IsValid("key:no.such.key"));
        Assert.True(PrivacyRetention.IsValid("key:privacy.removal.receipt_keep_days"));
    }

    [Fact]
    public void Every_descriptor_has_its_four_texts_in_every_language()
    {
        foreach (var file in ResxFiles())
        {
            var resx = Resx(file);
            foreach (var d in PrivacyCatalog.All)
            foreach (var part in Parts)
                Assert.True(resx.TryGetValue($"Privacy.Store.{d.Key}.{part}", out var text) && !string.IsNullOrWhiteSpace(text), $"{file}: Privacy.Store.{d.Key}.{part}");
        }
    }

    [Fact]
    public void Every_group_audience_and_retention_text_exists_in_every_language()
    {
        var keys = new List<string>();
        keys.AddRange(StoreGroups.Order.SelectMany(g => new[] { $"Privacy.Group.{g}.Title", $"Privacy.Group.{g}.Lead" }));
        keys.AddRange(Enum.GetNames<StoreAudience>().Select(a => $"Privacy.Audience.{a}"));
        keys.AddRange(new[] { "Privacy.Retention.Account", "Privacy.Retention.Session", "Privacy.Retention.Browser", "Privacy.Retention.Forever" });
        keys.AddRange(new[] { "One", "Two", "Few", "Many", "Other" }.Select(s => "Privacy.Retention.Days." + s));
        keys.AddRange(PrivacyCatalog.All.Where(d => d.RetentionRule.StartsWith("text:", StringComparison.Ordinal)).Select(d => "Privacy.Retention.Text." + d.RetentionRule[5..]));
        foreach (var file in ResxFiles())
        {
            var resx = Resx(file);
            foreach (var key in keys)
                Assert.True(resx.ContainsKey(key), $"{file}: {key}");
        }
    }

    [Fact]
    public void Every_store_the_user_may_clear_has_code_that_clears_it()
    {
        var withStore = UserTableStores.Keys.ToHashSet(StringComparer.Ordinal);
        var tables = PrivacyCatalog.All.Where(d => d.Kind == StoreKind.Table && d.UserClearable).Select(d => d.Key).ToList();
        Assert.NotEmpty(tables);
        Assert.All(tables, key => Assert.Contains(key, withStore));
        // A store with a row-count code must belong to a descriptor, or the page could never show it.
        Assert.All(withStore, key => Assert.NotNull(PrivacyCatalog.Find(key)));
    }

    [Fact]
    public void Every_cookie_in_the_code_is_in_the_catalog()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var constant = new Regex(@"(?:CookieName|EndedCookieName|CheckedCookie|CookiePrefix|LegacyCookiePrefix|const\s+string\s+Name)\s*=\s*""([^""]+)""");
        var direct = new Regex(@"Cookie\.Name\s*=\s*""([^""]+)""");
        foreach (var file in Directory.EnumerateFiles(RepoPaths.AppRoot(), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            foreach (Match m in direct.Matches(text))
                found.Add(m.Groups[1].Value);
            if (!text.Contains("Cookie", StringComparison.Ordinal))
                continue;
            foreach (Match m in constant.Matches(text))
            {
                var value = m.Groups[1].Value;
                if (value.Length > 2 && !value.Contains(' ') && !value.StartsWith("//", StringComparison.Ordinal))
                    found.Add(value);
            }
        }

        Assert.Contains(".KingshotUtils.User", found); // the scan works
        Assert.Contains("kc_seen", found);
        var unknown = found.Where(n => !Covered(n)).ToList();
        Assert.True(unknown.Count == 0, "Cookies the code uses that the privacy catalog does not describe (add a descriptor with its four texts): " + string.Join(", ", unknown));
    }

    [Fact]
    public void Every_local_and_session_storage_key_in_the_scripts_is_in_the_catalog()
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);
        var literal = new Regex(@"(?:localStorage|sessionStorage)\.(?:get|set|remove)Item\(\s*""([^""]+)""");
        var named = new Regex(@"(?:const|let|var)\s+(?:KEY|key|storeKey|reloadKey)\s*=\s*""([^""]+)""");
        var js = Path.Combine(RepoPaths.AppRoot(), "wwwroot", "js");
        foreach (var file in Directory.EnumerateFiles(js, "*.js", SearchOption.AllDirectories).Where(f => !f.Contains("lib", StringComparison.Ordinal)))
        {
            var text = File.ReadAllText(file);
            if (!text.Contains("localStorage", StringComparison.Ordinal) && !text.Contains("sessionStorage", StringComparison.Ordinal))
                continue;
            foreach (Match m in literal.Matches(text))
                found.Add(m.Groups[1].Value);
            foreach (Match m in named.Matches(text))
                found.Add(m.Groups[1].Value);
        }

        Assert.Contains("ku.me.governor", found); // the scan works
        var unknown = found.Where(n => !Covered(n)).ToList();
        Assert.True(unknown.Count == 0, "Storage keys the scripts use that the privacy catalog does not describe: " + string.Join(", ", unknown));
    }

    /// <summary>A name is covered by an exact entry, or by an entry ending in <c>*</c> that it starts with (<c>ks-auto-reload:</c> is covered by <c>ks-auto-reload:*</c>).</summary>
    private static bool Covered(string name) =>
        PrivacyCatalog.BrowserNames.Any(n => n == name || (n.EndsWith('*') && name.StartsWith(n[..^1], StringComparison.Ordinal)));

    [Fact]
    public void Privacy_settings_are_in_the_catalog_with_words_in_every_language()
    {
        foreach (var key in new[] { "privacy.removal.review_target_days", "privacy.removal.contact_keep_days", "privacy.removal.receipt_keep_days", "privacy.removal.note_max_length", "privacy.status.per_ip_per_minute", "privacy.sweep.interval_minutes" })
        {
            var def = SettingsCatalog.TryFind(key);
            Assert.NotNull(def);
            Assert.Equal(SettingType.Int, def!.Type);
            foreach (var file in ResxFiles())
            {
                var resx = Resx(file);
                Assert.True(resx.ContainsKey(def.LabelKey), $"{file}: {def.LabelKey}");
            }
        }
    }

    [Fact]
    public void The_removal_status_path_is_hidden_wherever_a_path_is_logged()
    {
        var token = new string('a', 43);
        var redacted = SensitivePaths.Redact($"GET /privacy/removal/{token}?x=1 failed");
        Assert.DoesNotContain(token, redacted);
        Assert.Contains("/privacy/removal/", redacted);
    }

    [Theory]
    [InlineData("", false)]
    [InlineData("short", false)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", true)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa!", false)]
    [InlineData("aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", false)]
    public void Only_a_43_character_url_safe_string_looks_like_a_receipt_token(string value, bool expected) =>
        Assert.Equal(expected, ReceiptTokens.LooksLikeToken(value));

    [Fact]
    public void A_generated_token_looks_like_one()
    {
        var (token, _) = ReceiptTokens.Create();
        Assert.True(ReceiptTokens.LooksLikeToken(token));
        Assert.False(ReceiptTokens.LooksLikeToken(null));
    }

    [Fact]
    public void Stores_that_one_click_cannot_clear_point_to_the_page_that_manages_them()
    {
        Assert.Equal("/account/verify", MyDataLinks.For("governor_links"));
        Assert.Equal(MyDataLinks.DeleteAccount, MyDataLinks.For("users"));
    }

    [Theory]
    [InlineData("""{}""", true)]
    [InlineData("""{"en":"Write to us","ar":"اكتب لنا"}""", true)]
    [InlineData("""["en"]""", false)]
    [InlineData("""{"en":5}""", false)]
    [InlineData("""{"e":"x"}""", false)]
    public void Contact_text_setting_accepts_only_a_language_to_text_object(string json, bool valid)
    {
        var def = SettingsCatalog.TryFind("privacy.contact_text")!;
        var value = System.Text.Json.JsonDocument.Parse(json).RootElement.Clone();
        Assert.Equal(valid, SettingValues.Check(def, value) is null);
        Assert.NotNull(SettingsCatalog.TryFind("privacy.my_data.clear_enabled"));
    }

    [Fact]
    public void My_data_is_gated_by_its_own_signed_in_feature_key_with_words_in_every_language()
    {
        var feature = Kingshot_Utils.Features.Access.FeatureCatalog.Find(Kingshot_Utils.Features.SitePages.Controllers.AccountPrivacyController.FeatureKey);
        Assert.NotNull(feature);
        Assert.Equal("signed-in", feature!.Audience);
        Assert.False(feature.Previewable);
        foreach (var file in ResxFiles())
        {
            var resx = Resx(file);
            Assert.True(resx.ContainsKey("Feature.account.privacy.Name"), file);
            Assert.True(resx.ContainsKey("Feature.account.privacy.Description"), file);
        }
    }

    [Fact]
    public void Every_browser_store_the_user_may_clear_has_a_row_the_script_clears()
    {
        var clearable = PrivacyCatalog.All.Where(d => d.Kind == StoreKind.BrowserKey && d.UserClearable).Select(d => d.Key).Order().ToList();
        Assert.Equal(clearable, MyDataLinks.BrowserRows.Select(r => r.Store).Order().ToList());
        var script = File.ReadAllText(Path.Combine(RepoPaths.AppRoot(), "wwwroot", "js", "features", "my-data.js"));
        foreach (var (attr, store) in MyDataLinks.BrowserRows)
        {
            Assert.Contains($"\"{attr}\"", script);
            Assert.All(PrivacyCatalog.Find(store)!.Names!, name => Assert.Contains($"\"{name}\"", script));
        }

        foreach (var file in ResxFiles())
        {
            var resx = Resx(file);
            foreach (var key in new[] { "MyData.Browser.Title", "MyData.Browser.Set", "MyData.Browser.Done", "MyData.Browser.Failed" })
                Assert.True(resx.ContainsKey(key), $"{file}: {key}");
        }
    }
}
