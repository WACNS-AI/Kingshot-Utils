using Microsoft.AspNetCore.Mvc.ViewFeatures;

namespace Kingshot_Utils.Models;

/// <summary>
/// The view data a page hands <c>_ApiProblem</c> so its notice can poll for a fetch that runs in the background:
/// <c>&lt;partial name="_ApiProblem" model="data.Status" view-data="@FetchingViewData.For(ViewData, data.FetchingKey)" /&gt;</c>.
/// </summary>
public static class FetchingViewData
{
    public const string Key = "FetchingKey";

    /// <summary>
    /// <c>HttpContext.Items</c> entries a page's body leaves for the layout's head when a Refresh-button result is still updating
    /// (the body renders before the layout): the address to reload to (the page without its <c>refreshed</c> flag), and the seconds to wait.
    /// The layout turns them into the no-script meta refresh.
    /// </summary>
    public const string ReloadUrlItem = "ks-refresh-reload-url";

    public const string ReloadSecondsItem = "ks-refresh-reload-seconds";

    /// <summary>A copy of <paramref name="parent"/> carrying <paramref name="fetchingKey"/> (null for a page that is not waiting on a background fetch).</summary>
    public static ViewDataDictionary For(ViewDataDictionary parent, string? fetchingKey) => new(parent) { [Key] = fetchingKey };
}
