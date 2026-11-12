// The assembly is named "Kingshot-Utils" but resources are embedded under the root namespace.
[assembly: Microsoft.Extensions.Localization.RootNamespace("Kingshot_Utils")]

// Lives in the root namespace so IStringLocalizer<SharedResource> resolves Resources/SharedResource(.ar).resx.
// ReSharper disable once CheckNamespace
namespace Kingshot_Utils;

/// <summary>Marker type for the site-wide string table in Resources/SharedResource*.resx.</summary>
public sealed class SharedResource;
