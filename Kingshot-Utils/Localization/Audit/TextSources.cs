using System.Globalization;
using Kingshot_Utils.Features.Events;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Localization.Audit;

/// <summary>The interface text in the resource files (<see cref="ResxAuditor"/>).</summary>
public sealed class ResxTextSource(ISettings settings) : ILocalizedTextSource
{
    public string SourceKey => ResxAuditor.SourceKey;

    public string LabelKey => "Admin.Languages.Source.resx";

    public async Task<IReadOnlyList<MissingText>> FindMissingAsync(IReadOnlyList<CultureInfo> enabled, CultureInfo defaultCulture, CancellationToken ct)
    {
        var allowed = await settings.GetAsync(I18nSettings.SameAsEnglishOk, ct);
        var reference = ResxAuditor.ReadCulture(defaultCulture) ?? new Dictionary<string, string>();
        var found = new List<MissingText>();
        foreach (var culture in enabled.Where(c => c.Name != defaultCulture.Name))
            found.AddRange(ResxAuditor.Compare(culture.Name, reference, ResxAuditor.ReadCulture(culture), allowed));
        return found;
    }

    /// <summary>The enabled cultures that have no resource file: pages show the default language for them.</summary>
    public static IReadOnlyList<string> WithoutFile(IReadOnlyList<CultureInfo> enabled) =>
        enabled.Where(c => ResxAuditor.ReadCulture(c) is null).Select(c => c.Name).ToList();
}

/// <summary>The site name per language (Settings, Languages).</summary>
public sealed class SiteNameTextSource(ISiteSettingsService settings) : ILocalizedTextSource
{
    public string SourceKey => "sitename";

    public string LabelKey => "Admin.Languages.Source.sitename";

    public async Task<IReadOnlyList<MissingText>> FindMissingAsync(IReadOnlyList<CultureInfo> enabled, CultureInfo defaultCulture, CancellationToken ct)
    {
        var s = await settings.GetAsync(ct);
        var found = new List<MissingText>();
        foreach (var culture in enabled.Where(c => c.Name != defaultCulture.Name))
        {
            var has = s.LocalizedSiteNames.TryGetValue(culture.TwoLetterISOLanguageName, out var name) && !string.IsNullOrWhiteSpace(name);
            if (!has)
                found.Add(new MissingText(SourceKey, "SiteName", culture.Name, AuditProblems.Missing, "/admin/settings", s.NameFor(defaultCulture.Name)));
        }

        return found;
    }
}

/// <summary>The name (and description, where the default language has one) of every event type per language.</summary>
public sealed class EventTypesTextSource(EventTypeStore store) : ILocalizedTextSource
{
    public string SourceKey => "eventtypes";

    public string LabelKey => "Admin.Languages.Source.eventtypes";

    public async Task<IReadOnlyList<MissingText>> FindMissingAsync(IReadOnlyList<CultureInfo> enabled, CultureInfo defaultCulture, CancellationToken ct)
    {
        var found = new List<MissingText>();
        var defaultLanguage = defaultCulture.TwoLetterISOLanguageName;
        foreach (var t in await store.AllAsync(ct))
        {
            var href = "/admin/event-types/" + t.Id.ToString(CultureInfo.InvariantCulture);
            foreach (var culture in enabled.Where(c => c.Name != defaultCulture.Name))
            {
                // The editor stores a regional culture under its full name; LocalizedText.Pick checks that before the language.
                var lang = Has(t.Names, culture.Name) ? culture.Name : culture.TwoLetterISOLanguageName;
                var descLang = Has(t.Descriptions, culture.Name) ? culture.Name : culture.TwoLetterISOLanguageName;
                if (!Has(t.Names, lang))
                    found.Add(new MissingText(SourceKey, t.Slug, culture.Name, AuditProblems.Missing, href, t.Names.GetValueOrDefault(defaultLanguage) ?? t.Slug));
                if (Has(t.Descriptions, defaultLanguage) && !Has(t.Descriptions, descLang))
                    found.Add(new MissingText(SourceKey, t.Slug + " (description)", culture.Name, AuditProblems.Missing, href, t.Descriptions[defaultLanguage]));
            }
        }

        return found;
    }

    private static bool Has(IReadOnlyDictionary<string, string> texts, string language) =>
        texts.TryGetValue(language, out var v) && !string.IsNullOrWhiteSpace(v);
}
