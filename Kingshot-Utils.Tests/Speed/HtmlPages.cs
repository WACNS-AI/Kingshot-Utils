using Kingshot_Utils.Tests.Pages;

namespace Kingshot_Utils.Tests.Speed;

/// <summary>The route template of every HTML page, as theory data for the speed tests.</summary>
public static class HtmlPages
{
    public static IEnumerable<object[]> Templates() =>
        RouteCatalog.All.Where(s => s.Kind == PageKind.Html).Select(s => new object[] { s.Template });
}
