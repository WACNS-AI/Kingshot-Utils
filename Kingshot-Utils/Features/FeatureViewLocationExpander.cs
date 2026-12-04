using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Razor;

namespace Kingshot_Utils.Features;

/// <summary>
/// Lets a feature keep its views next to its controller: a controller in <c>Kingshot_Utils.Features.&lt;Name&gt;…</c> also
/// looks in <c>/Features/&lt;Name&gt;/Views/{controller}/</c> and <c>/Features/&lt;Name&gt;/Views/Shared/</c> before the
/// default <c>/Views</c> folders. Controllers outside a feature namespace are untouched. View components rendered from
/// a feature controller resolve the same way (their view name is <c>Components/&lt;Name&gt;/&lt;View&gt;</c>, so
/// <c>/Features/&lt;Name&gt;/Views/Shared/Components/…</c> is found); one rendered from a layout or another feature's
/// view keeps the default <c>/Views/Shared/Components</c> folder.
/// </summary>
public sealed class FeatureViewLocationExpander : IViewLocationExpander
{
    private const string ValueKey = "feature";
    private const string Prefix = "Kingshot_Utils.Features.";

    public void PopulateValues(ViewLocationExpanderContext context)
    {
        // Part of the view cache key: two features may both have an "Index" view for the same controller name.
        var feature = FeatureOf(context);
        if (feature is not null)
            context.Values[ValueKey] = feature;
    }

    public IEnumerable<string> ExpandViewLocations(ViewLocationExpanderContext context, IEnumerable<string> viewLocations)
    {
        if (!context.Values.TryGetValue(ValueKey, out var feature) || string.IsNullOrEmpty(feature))
            return viewLocations;
        return new[] { $"/Features/{feature}/Views/{{1}}/{{0}}.cshtml", $"/Features/{feature}/Views/Shared/{{0}}.cshtml" }.Concat(viewLocations);
    }

    /// <summary>The first namespace segment after <c>Kingshot_Utils.Features.</c>, or null when the controller is not inside a feature.</summary>
    internal static string? FeatureOf(ViewLocationExpanderContext context)
    {
        var ns = (context.ActionContext.ActionDescriptor as ControllerActionDescriptor)?.ControllerTypeInfo.Namespace;
        if (ns is null)
            return null;
        if (!ns.StartsWith(Prefix, StringComparison.Ordinal))
            return null;
        var rest = ns.AsSpan(Prefix.Length);
        var dot = rest.IndexOf('.');
        var name = (dot < 0 ? rest : rest[..dot]).ToString();
        return name.Length == 0 ? null : name;
    }
}
