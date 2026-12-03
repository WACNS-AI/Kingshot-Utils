namespace Kingshot_Utils.Tests.Deploy;

/// <summary>Guards the server's compose file and setup script as text (no YAML parser in the test project).</summary>
public class ComposeFileTests
{
    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Kingshot-Utils.slnx")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    private static string Read(params string[] parts) => File.ReadAllText(Path.Combine([RepoRoot(), .. parts]));

    /// <summary>
    /// The text of one service under <c>services:</c>: from its two-space key to the next key at the same level or
    /// shallower (a sibling service or a top-level key).
    /// </summary>
    private static string ServiceBlock(string compose, string name)
    {
        var lines = compose.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var start = Array.FindIndex(lines, l => l == $"  {name}:");
        Assert.True(start >= 0, $"service '{name}' not found");
        var end = start + 1;
        while (end < lines.Length && (lines[end].Trim().Length == 0 || lines[end].StartsWith("   ")))
            end++;
        return string.Join('\n', lines[start..end]);
    }

    [Fact]
    public void The_app_has_a_healthcheck_and_every_service_a_memory_limit()
    {
        var compose = Read("deploy", "oracle", "compose.yml");

        Assert.Contains("--healthcheck", ServiceBlock(compose, "app"));
        foreach (var service in new[] { "db", "app", "cloudflared" })
            Assert.Contains("mem_limit:", ServiceBlock(compose, service));
    }

    [Fact]
    public void Setup_installs_the_heal_job()
    {
        var setup = Read("deploy", "oracle", "setup.sh");

        Assert.Contains("kingshot-heal", setup);
        Assert.Contains("health=unhealthy", setup);
    }
}
