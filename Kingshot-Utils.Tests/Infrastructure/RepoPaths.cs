namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// Where the app's source files are, for tests that read them. A feature's views may live in
/// <c>Kingshot-Utils/Features/&lt;Name&gt;/Views</c> instead of <c>Kingshot-Utils/Views</c>, so tests that scan views
/// go through here and keep working when a feature moves.
/// </summary>
public static class RepoPaths
{
    /// <summary>The folder that holds Kingshot-Utils.slnx.</summary>
    public static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    /// <summary>The app project folder (Kingshot-Utils/).</summary>
    public static string AppRoot() => Path.Combine(RepoRoot(), "Kingshot-Utils");

    /// <summary>Views/ plus every Features/&lt;Name&gt;/Views folder.</summary>
    public static IReadOnlyList<string> ViewRoots() => ViewRootsIn(AppRoot());

    internal static IReadOnlyList<string> ViewRootsIn(string appRoot)
    {
        var roots = new List<string> { Path.Combine(appRoot, "Views") };
        var features = Path.Combine(appRoot, "Features");
        if (Directory.Exists(features))
            roots.AddRange(
                Directory.EnumerateDirectories(features, "Views", SearchOption.AllDirectories).Where(d => !IsUnderBuildOutput(d))
            );
        return roots;
    }

    /// <summary>Every file matching <paramref name="pattern"/> (for example "*.cshtml") under any view root.</summary>
    public static IEnumerable<string> ViewFiles(string pattern = "*.cshtml") => ViewFilesIn(ViewRoots(), pattern);

    internal static IEnumerable<string> ViewFilesIn(IEnumerable<string> roots, string pattern) =>
        roots.SelectMany(r => Directory.EnumerateFiles(r, pattern, SearchOption.AllDirectories));

    /// <summary>The virtual path ("~/…") of the view file at <paramref name="relative"/> (such as "Home/Index.cshtml") under whichever view root has it.</summary>
    public static string ViewVirtualPath(string relative)
    {
        var app = AppRoot();
        var root = ViewRoots().FirstOrDefault(r => File.Exists(Path.Combine(r, relative)));
        Assert.True(root is not null, $"no view root has {relative}");
        return "~/" + Path.GetRelativePath(app, Path.Combine(root!, relative)).Replace(Path.DirectorySeparatorChar, '/');
    }

    private static bool IsUnderBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")
        || path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}");
}
