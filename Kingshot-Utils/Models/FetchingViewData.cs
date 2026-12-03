using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Kingshot_Utils.Models;

/// <summary>
/// The view data a page hands <c>_ApiProblem</c> so its notice can poll for a fetch that runs in the background:
/// <c>&lt;partial name="_ApiProblem" model="data.Status" view-data="@FetchingViewData.For(ViewData, data.FetchingKey)" /&gt;</c>.
/// </summary>
public static class FetchingViewData
{
    public const string Key = "FetchingKey";

    /// <summary>A copy of <paramref name="parent"/> carrying <paramref name="fetchingKey"/> (null for a page that is not waiting on a background fetch).</summary>
    public static ViewDataDictionary For(ViewDataDictionary parent, string? fetchingKey) => new(parent) { [Key] = fetchingKey };
}
