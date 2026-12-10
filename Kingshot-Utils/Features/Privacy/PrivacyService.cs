using System.Globalization;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Privacy;

/// <summary>How long a store keeps what it holds, after the rule met the live settings. <see cref="Kind"/> is <c>days</c>, <c>forever</c>, <c>account</c>, <c>session</c>, <c>browser</c> or <c>text</c>.</summary>
public sealed record RetentionValue(string Kind, int Days = 0, string? Text = null);

/// <summary>One row of the generated tables: the descriptor with its words and its retention already resolved.</summary>
public sealed record StoreRow(StoreDescriptor Descriptor, string Name, string What, string Why, string Remove, string Retention, string Audience);

public sealed record StoreGroupVm(string Group, string Title, string Lead, IReadOnlyList<StoreRow> Rows);

/// <summary>What a store holds about the signed-in user.</summary>
public sealed record MyStoreRow(StoreRow Row, long Count, DateTime? LastChangeUtc, bool CanClear);

public static class PrivacyRetention
{
    /// <summary>The rule against the live site settings and the catalog values it names; <paramref name="catalogDays"/> reads a catalog key (days).</summary>
    public static RetentionValue Resolve(string rule, SiteSettings site, Func<string, int> catalogDays)
    {
        var (head, tail) = Split(rule);
        switch (head)
        {
            case "account":
            case "session":
            case "browser":
                return new RetentionValue(head);
            case "until-removed":
                return new RetentionValue("forever");
            case "text":
                return new RetentionValue("text", Text: tail);
            case "days":
                return Days(int.Parse(tail, CultureInfo.InvariantCulture));
            case "setting":
                var property = typeof(SiteSettings).GetProperty(tail) ?? throw new ArgumentException($"SiteSettings has no property '{tail}'.");
                return Days(Convert.ToInt32(property.GetValue(site), CultureInfo.InvariantCulture));
            case "key":
                return Days(catalogDays(tail));
            default:
                throw new ArgumentException($"Unknown retention rule '{rule}'.");
        }
    }

    /// <summary>Whether the rule's syntax is known and its part after the colon resolves (a test uses it on every descriptor).</summary>
    public static bool IsValid(string rule)
    {
        var (head, tail) = Split(rule);
        return head switch
        {
            "account" or "session" or "browser" or "until-removed" => tail.Length == 0,
            "text" => tail.Length > 0,
            "days" => int.TryParse(tail, NumberStyles.None, CultureInfo.InvariantCulture, out _),
            "setting" => typeof(SiteSettings).GetProperty(tail)?.PropertyType == typeof(int),
            "key" => SettingsCatalog.TryFind(tail) is { Type: SettingType.Int },
            _ => false,
        };
    }

    private static RetentionValue Days(int days) => days <= 0 ? new RetentionValue("forever") : new RetentionValue("days", days);

    private static (string Head, string Tail) Split(string rule)
    {
        var i = rule.IndexOf(':');
        return i < 0 ? (rule, "") : (rule[..i], rule[(i + 1)..]);
    }
}

/// <summary>
/// Builds the privacy page's tables from <see cref="PrivacyCatalog"/>, the live settings and the resources, and answers the signed-in user's
/// "what do you hold about me" with a count per store. Clearing goes through the store's own <see cref="IPrivacyStore"/>.
/// </summary>
public sealed class PrivacyService(
    IEnumerable<IPrivacyStore> stores,
    ISettings settings,
    ISiteSettingsService site,
    IStringLocalizer<SharedResource> l,
    Kingshot_Utils.Data.IMySqlDb db
)
{
    private readonly IReadOnlyDictionary<string, IPrivacyStore> _stores = stores.ToDictionary(s => s.Key, StringComparer.Ordinal);

    /// <summary>The public page's groups: every store, grouped, with words and retention for the current language.</summary>
    public async Task<IReadOnlyList<StoreGroupVm>> GroupsAsync(CancellationToken ct)
    {
        var rows = await RowsAsync(ct);
        return StoreGroups
            .Order.Select(g => new StoreGroupVm(g, l[$"Privacy.Group.{g}.Title"].Value, l[$"Privacy.Group.{g}.Lead"].Value, rows.Where(r => r.Descriptor.Group == g).ToList()))
            .Where(g => g.Rows.Count > 0)
            .ToList();
    }

    public async Task<IReadOnlyList<StoreRow>> RowsAsync(CancellationToken ct)
    {
        var s = await site.GetAsync(ct);
        var days = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in PrivacyCatalog.All.Where(d => d.RetentionRule.StartsWith("key:", StringComparison.Ordinal)))
        {
            var key = d.RetentionRule[4..];
            days[key] = await settings.GetAsync(new SettingKey<int>(key), ct);
        }

        return PrivacyCatalog.All.Select(d => Row(d, s, days)).ToList();
    }

    private StoreRow Row(StoreDescriptor d, SiteSettings s, IReadOnlyDictionary<string, int> catalogDays) =>
        new(
            d,
            l[$"Privacy.Store.{d.Key}.Name"].Value,
            l[$"Privacy.Store.{d.Key}.What"].Value,
            l[$"Privacy.Store.{d.Key}.Why"].Value,
            l[$"Privacy.Store.{d.Key}.Remove"].Value,
            RetentionText(PrivacyRetention.Resolve(d.RetentionRule, s, k => catalogDays.GetValueOrDefault(k))),
            l[$"Privacy.Audience.{d.Audience}"].Value
        );

    public string RetentionText(RetentionValue v) =>
        v.Kind switch
        {
            "account" => l["Privacy.Retention.Account"].Value,
            "session" => l["Privacy.Retention.Session"].Value,
            "browser" => l["Privacy.Retention.Browser"].Value,
            "forever" => l["Privacy.Retention.Forever"].Value,
            "text" => l[$"Privacy.Retention.Text.{v.Text}"].Value,
            _ => string.Format(CultureInfo.CurrentCulture, l[Plural.Key("Privacy.Retention.Days", v.Days)].Value, v.Days.ToString("N0", CultureInfo.CurrentCulture)),
        };

    /// <summary>The owner's contact line for the privacy page in the current language, or null when none is set (<c>privacy.contact_text</c>).</summary>
    public async Task<string?> ContactTextAsync(CancellationToken ct) =>
        Features.Verification.VerifySettings.StepsFor(await settings.GetAsync(PrivacySettings.ContactText, ct), CultureInfo.CurrentUICulture.Name);

    /// <summary>Whether <c>/account/privacy</c> may offer Clear buttons (<c>privacy.my_data.clear_enabled</c>).</summary>
    public Task<bool> ClearEnabledAsync(CancellationToken ct) => settings.GetAsync(PrivacySettings.MyDataClearEnabled, ct);

    /// <summary>What the site holds about this user: one row per store that counts rows per user, empty ones included.</summary>
    public async Task<IReadOnlyList<MyStoreRow>> MineAsync(long userId, CancellationToken ct)
    {
        var rows = (await RowsAsync(ct)).Where(r => _stores.ContainsKey(r.Descriptor.Key)).ToList();
        var clearEnabled = await settings.GetAsync(PrivacySettings.MyDataClearEnabled, ct);
        var counted = await UserTableStores.CountAllAsync(db, rows.Select(r => _stores[r.Descriptor.Key]), userId, ct);
        var mine = new List<MyStoreRow>();
        foreach (var row in rows)
        {
            var count = counted.TryGetValue(row.Descriptor.Key, out var c) ? c : await _stores[row.Descriptor.Key].CountForUserAsync(userId, ct);
            mine.Add(new MyStoreRow(row, count.Rows, count.LastChangeUtc, row.Descriptor.UserClearable && clearEnabled));
        }

        return mine;
    }

    /// <summary>Clears one store for this user. Null when the key is unknown or the store may not be cleared by one click.</summary>
    public async Task<int?> ClearAsync(long userId, string key, CancellationToken ct)
    {
        if (PrivacyCatalog.Find(key) is not { UserClearable: true } || !_stores.TryGetValue(key, out var store))
            return null;
        if (!await settings.GetAsync(PrivacySettings.MyDataClearEnabled, ct))
            return null;
        return await store.ClearForUserAsync(userId, ct);
    }
}
