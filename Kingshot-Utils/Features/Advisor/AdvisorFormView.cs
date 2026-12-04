using System.Globalization;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.Localization;

namespace Kingshot_Utils.Features.Advisor;

/// <summary>What the advisor page's sections share: the choices of a select in the reader's language, and a section's fill count.</summary>
public static class AdvisorFormView
{
    /// <summary>
    /// The choices of an advisor select, named from the string table (<c>Advisor.Enum.{Type}.{Value}</c>). Each posts the
    /// enum's number, as the framework's enum list did, so a saved choice reads back selected.
    /// </summary>
    public static IEnumerable<SelectListItem> Options<T>(IStringLocalizer l)
        where T : struct, Enum =>
        Enum.GetValues<T>()
            .Select(value => new SelectListItem(
                l[$"Advisor.Enum.{typeof(T).Name}.{value}"].Value,
                Convert.ToInt32(value, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
            ));

    /// <summary>How many of a section's values are filled in (text that is not blank, any number or date).</summary>
    public static int Filled(params object?[] values) =>
        values.Count(v => v is not null && (v is not string text || !string.IsNullOrWhiteSpace(text)));

    /// <summary>
    /// True when the save was refused for one of <paramref name="names"/> (a field, or a group such as "Account.Promotion" or
    /// "Account.Troops" and everything under it), so its section opens to show the message.
    /// </summary>
    public static bool HasError(ModelStateDictionary state, params string[] names) =>
        state.Any(entry =>
            entry.Value.Errors.Count > 0
            && names.Any(name =>
                entry.Key == name
                || entry.Key.StartsWith(name + ".", StringComparison.Ordinal)
                || entry.Key.StartsWith(name + "[", StringComparison.Ordinal)
            )
        );
}
