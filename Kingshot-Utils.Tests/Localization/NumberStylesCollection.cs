using System.Text.Json;
using Kingshot_Utils.Localization;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.Localization;

/// <summary>
/// For the test classes that read or change <see cref="LanguageNumberStyles.Active"/>. That is one value for the whole
/// process: a site's middleware sets it from the site's own setting on every request, which is right for a server that
/// runs one site and wrong for a test run that starts thousands. A test here saves Arabic with a decimal comma and
/// opens a page; until some other site served a request, the display helpers printed "4,47" for every test that
/// called them outside a request. On CI (2026-12-09) that failed three tests of <see cref="NumberAndEventNameTests"/>
/// that ran beside it.
/// <para>
/// Classes in this collection never run at the same time, and each test starts and ends with the default styles.
/// </para>
/// </summary>
internal static class NumberStylesCollection
{
    public const string Name = "Number styles";

    /// <summary>Puts back the styles a new site has (the default of <c>i18n.number_styles</c>).</summary>
    public static void RestoreDefault() =>
        LanguageNumberStyles.Use(LanguageNumberStyles.Parse((JsonElement)SettingsCatalog.Find("i18n.number_styles").Default));
}
