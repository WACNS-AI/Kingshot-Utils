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
    public void The_image_carries_the_health_check()
    {
        // In the image, not in compose: a rollback runs the current compose file against an older image, and an older
        // image has no check, so the self-heal job leaves it alone.
        var line = Read("Dockerfile").Split('\n').Select(l => l.TrimEnd('\r')).Single(l => l.StartsWith("HEALTHCHECK "));

        foreach (
            var part in new[]
            {
                "--interval=30s",
                "--timeout=10s",
                "--retries=3",
                "--start-period=900s",
                "\"dotnet\", \"Kingshot-Utils.dll\", \"--healthcheck\"",
            }
        )
            Assert.Contains(part, line);
    }

    [Fact]
    public void Compose_files_do_not_define_the_app_health_check()
    {
        // Same reason as above: the health check comes from the image, so a rollback to an image without it is not
        // judged by a check from the current compose file.
        Assert.DoesNotContain("healthcheck:", ServiceBlock(Read("deploy", "oracle", "compose.yml"), "app"));
        Assert.DoesNotContain("healthcheck:", ServiceBlock(Read("docker-compose.yml"), "app"));
    }

    [Fact]
    public void The_deploy_tells_the_site_which_commit_it_runs()
    {
        // A merge deploys the image its pull request run built and tested, unchanged, and that image carries the pull
        // request's test-merge commit. The deploy job writes the commit on main to .env; the site must get it from
        // there, or /healthz reports the wrong commit and the deploy's readiness check never passes.
        Assert.Contains("APP_COMMIT: ${APP_COMMIT:-unknown}", ServiceBlock(Read("deploy", "oracle", "compose.yml"), "app"));

        var workflow = Read(".github", "workflows", "image.yml");
        Assert.Contains("echo \"APP_COMMIT='$EXPECTED_COMMIT'\" >> deploy/oracle/.env", workflow);
        Assert.Contains("[ \"$commit\" = \"$EXPECTED_COMMIT\" ]", workflow);
    }

    [Fact]
    public void Every_service_has_a_memory_limit()
    {
        var compose = Read("deploy", "oracle", "compose.yml");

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

    [Fact]
    public void Setup_keeps_only_the_newest_app_images()
    {
        // Each deploy pulls a new sha- image, and docker image prune only removes untagged ones: without this the
        // server's disk fills, one image per deploy.
        var setup = Read("deploy", "oracle", "setup.sh");

        Assert.Contains("KEEP_IMAGES=10", setup);
        Assert.Contains("--filter 'reference=ghcr.io/*/kingshot-utils'", setup);
        Assert.Contains("xargs -r docker rmi >/dev/null 2>&1 || true", setup);
    }
}
