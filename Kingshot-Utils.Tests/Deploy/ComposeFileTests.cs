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
    public void CI_unit_and_journey_MySQL_images_match()
    {
        // P1: the unit shards (docker run) and the journey shards (service container) must test the same MySQL.
        var workflow = Read(".github", "workflows", "image.yml");
        var run = System.Text.RegularExpressions.Regex.Match(workflow, @"docker run [^\n]*--name mysql[^\n]* (mysql:[\w.\-]+)");
        var service = System.Text.RegularExpressions.Regex.Match(workflow, @"(?m)^\s+mysql:\s*\r?\n\s+image:\s*(mysql:[\w.\-]+)");
        Assert.True(run.Success, "unit shards' docker run image not found");
        Assert.True(service.Success, "journey shards' mysql service image not found");
        Assert.Equal(run.Groups[1].Value, service.Groups[1].Value);
        Assert.Equal("mysql:8.4", run.Groups[1].Value);
    }

    [Fact]
    public void Production_MySQL_matches_CI()
    {
        // P1: production, local dev and the AWS database node run the MySQL that CI tests.
        var workflow = Read(".github", "workflows", "image.yml");
        var ci = System.Text.RegularExpressions.Regex.Match(workflow, @"docker run [^\n]*--name mysql[^\n]* (mysql:[\w.\-]+)");
        Assert.True(ci.Success, "unit shards' docker run image not found");
        foreach (var file in new[] { Read("deploy", "oracle", "compose.yml"), Read("docker-compose.yml"), Read("deploy", "user-data-db.sh") })
        {
            var db = System.Text.RegularExpressions.Regex.Match(ServiceBlock(file, "db"), @"(?m)^\s+image:\s*(mysql:[\w.\-]+)\s*$");
            Assert.True(db.Success, "db service image not found");
            Assert.Equal(ci.Groups[1].Value, db.Groups[1].Value);
        }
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

        foreach (var service in new[] { "db", "app", "app-staging", "idle-floor", "cloudflared" })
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

    [Fact]
    public void The_staging_site_runs_the_live_image_on_its_own_database_user_and_master_key()
    {
        var staging = ServiceBlock(Read("deploy", "oracle", "compose.yml"), "app-staging");

        Assert.Contains("image: ${IMAGE:-ghcr.io/wacns-ai/kingshot-utils}:${IMAGE_TAG:-latest}", staging);
        Assert.Contains("profiles: [staging]", staging);
        Assert.Contains("mem_limit: 1g", staging);
        Assert.Contains("Database=kingshot_staging;User ID=kingshot_staging;Password=${STAGING_MYSQL_PASSWORD:-}", staging);
        Assert.Contains("Secrets__MasterKey: ${STAGING_SECRETS_MASTER_KEY:-}", staging);
        Assert.Contains("Staging__Enabled: \"true\"", staging);
        Assert.Contains("Jobs__Enabled: \"false\"", staging);
        // Nothing of live's: not its database, its user, its master key or its MightPulse key, and no published port.
        Assert.DoesNotContain("Database=kingshot;", staging);
        Assert.DoesNotContain("kingshot_test", staging);
        Assert.DoesNotContain("${MYSQL_PASSWORD}", staging);
        Assert.DoesNotContain("${SECRETS_MASTER_KEY}", staging);
        Assert.DoesNotContain("MightPulse", staging);
        Assert.DoesNotContain("ports:", staging);
    }

    [Fact]
    public void Setup_gives_the_staging_user_its_own_database_and_nothing_else()
    {
        var setup = Read("deploy", "oracle", "setup.sh");

        Assert.Contains("CREATE DATABASE IF NOT EXISTS kingshot_staging", setup);
        Assert.Contains("CREATE USER IF NOT EXISTS 'kingshot_staging'@'%'", setup);
        // A bare _ in a grant's database name matches any character: it must be escaped.
        Assert.Contains(@"GRANT ALL PRIVILEGES ON \`kingshot\\_staging\`.* TO 'kingshot_staging'@'%';", setup);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(setup, "GRANT "));
        Assert.DoesNotContain("kingshot_test", setup);
    }

    [Fact]
    public void The_staging_site_runs_only_with_its_own_secrets_and_a_master_key_unlike_live()
    {
        var workflow = Read(".github", "workflows", "image.yml");

        Assert.Contains("STAGING_MYSQL_PASSWORD: ${{ secrets.STAGING_MYSQL_PASSWORD }}", workflow);
        Assert.Contains("STAGING_SECRETS_MASTER_KEY: ${{ secrets.STAGING_SECRETS_MASTER_KEY }}", workflow);
        Assert.Contains("[ \"$STAGING_SECRETS_MASTER_KEY\" = \"$SECRETS_MASTER_KEY\" ]", workflow);
        Assert.Contains("echo \"COMPOSE_PROFILES='staging'\" >> deploy/oracle/.env", workflow);
    }

    [Fact]
    public void Live_starts_first_and_the_staging_site_follows_once_live_serves_the_commit()
    {
        var setup = Read("deploy", "oracle", "setup.sh");
        Assert.Contains("docker compose up -d --remove-orphans db app cloudflared idle-floor", setup);
        Assert.Contains("install -m 700 \"$SRC/staging-update.sh\" /opt/kingshot/staging-update.sh", setup);

        var update = Read("deploy", "oracle", "staging-update.sh");
        Assert.Contains("docker compose up -d --no-deps app-staging", update);
        Assert.Contains("\\\"commit\\\":\\\"${APP_COMMIT:-unknown}\\\"", update);

        var workflow = Read(".github", "workflows", "image.yml");
        var live = workflow.IndexOf("- name: Wait until the site serves this commit", StringComparison.Ordinal);
        var staging = workflow.IndexOf("- name: Update the staging site to the same image", StringComparison.Ordinal);
        Assert.True(live > 0 && staging > live, "the staging update must come after live serves the new commit");
        Assert.Contains("sudo /opt/kingshot/staging-update.sh 300", workflow[staging..]);
        Assert.Contains("continue-on-error: true", workflow[staging..]);
    }

    [Fact]
    public void The_weekly_refresh_loads_the_newest_backup_into_the_staging_database_only()
    {
        var setup = Read("deploy", "oracle", "setup.sh");
        Assert.Contains(
            "echo '30 4 * * 0 root /opt/kingshot/restore-drill.sh staging >> /var/log/kingshot-staging-refresh.log 2>&1' > /etc/cron.d/kingshot-staging-refresh",
            setup
        );

        var drill = Read("deploy", "oracle", "restore-drill.sh");
        Assert.Contains("drill) DRILL_DB=kingshot_restore_drill ;;", drill);
        Assert.Contains("staging) DRILL_DB=kingshot_staging_load ;;", drill);
        Assert.Contains("STAGING_DB=kingshot_staging\n", drill.Replace("\r\n", "\n"));
        Assert.Contains("--one-database", drill);
        // The downloaded dump (live data, password hashes included) is readable by root only, the CLI's own temp file too.
        Assert.Contains("umask 077", drill);
        Assert.Contains("dump_dir=$(mktemp -d /tmp/kingshot-restore.XXXXXX)", drill);
        // Every database the script drops or creates is one of the two fixed above: never live's, never the PC runs'.
        foreach (
            var m in System
                .Text.RegularExpressions.Regex.Matches(drill, @"(DROP|CREATE) DATABASE (IF EXISTS )?(\$\{\w+\}|\w+)")
                .Cast<System.Text.RegularExpressions.Match>()
        )
            Assert.Contains(m.Groups[3].Value, new[] { "${DRILL_DB}", "${STAGING_DB}" });
        Assert.DoesNotContain("kingshot_test", drill);
        // Staging is swapped only after the checks passed, and it is logged like the drill.
        Assert.True(
            drill.IndexOf("restored database has no applied migrations", StringComparison.Ordinal)
                < drill.IndexOf("load_into \"$STAGING_DB\"", StringComparison.Ordinal)
        );
        Assert.Contains("LOG=/var/log/kingshot-restore-drill.log", drill);
    }

    [Fact]
    public void The_app_services_start_after_a_healthy_database_and_run_under_an_init_process()
    {
        // 2026-12-14: after a reboot the app crashed at start-up (MySQL not up yet) but, as PID 1 without an init, stayed "Up"
        // with nothing listening, so the restart policy never fired. depends_on only helps on "compose up"; the app also waits itself.
        var compose = Read("deploy", "oracle", "compose.yml");
        foreach (var name in new[] { "app", "app-staging" })
        {
            var block = ServiceBlock(compose, name);
            Assert.Contains("init: true", block);
            Assert.Contains("condition: service_healthy", block);
            Assert.Contains("restart: unless-stopped", block);
        }

        Assert.Contains("init: true", ServiceBlock(Read("docker-compose.yml"), "app"));
    }

    [Fact]
    public void The_idle_floor_tops_memory_up_to_its_target_and_touches_nothing_else()
    {
        // Oracle reclaims an Always Free server whose processor, network and memory all stay under 20% for 7 days; the
        // site alone sits at about 19% memory. idle-floor.py holds only the gap up to its target, so it shrinks as data grows.
        var floor = ServiceBlock(Read("deploy", "oracle", "compose.yml"), "idle-floor");
        Assert.Contains("mem_limit: 2200m", floor);
        Assert.Contains("IDLE_FLOOR_TARGET_PERCENT: ${IDLE_FLOOR_TARGET_PERCENT:-25}", floor);
        Assert.Contains("IDLE_FLOOR_MAX_MB: ${IDLE_FLOOR_MAX_MB:-2048}", floor);
        Assert.Contains("- ./idle-floor.py:/idle-floor.py:ro", floor);
        Assert.Contains("network_mode: none", floor);
        Assert.DoesNotContain("depends_on:", floor);

        Assert.Contains("install -m 644 \"$SRC/idle-floor.py\" /opt/kingshot/idle-floor.py", Read("deploy", "oracle", "setup.sh"));

        var script = Read("deploy", "oracle", "idle-floor.py");
        Assert.Contains("want = total * TARGET_PERCENT // 100 - others", script);
        Assert.Contains("container_limit()", script);
        Assert.DoesNotContain("import socket", script);
    }

    [Fact]
    public void The_backup_stamps_success_only_after_the_upload_and_the_metric_sender_reads_it()
    {
        // The backup-late alarm (docs/ops/alarms.md) reads the stamp's age: a skipped or failed run must leave it old.
        var backup = Read("deploy", "oracle", "backup.sh");
        const string stamp = "date -u +%s > /var/lib/kingshot-ops/backup-ok";
        var at = backup.IndexOf(stamp, StringComparison.Ordinal);
        Assert.True(at > backup.IndexOf("backup skipped", StringComparison.Ordinal));
        Assert.True(at > backup.IndexOf("| gzip | aws s3 cp -", StringComparison.Ordinal));
        Assert.True(at < backup.IndexOf("aws s3 ls", StringComparison.Ordinal));
        Assert.Contains("set -euo pipefail", backup);

        var sender = Read("deploy", "oracle", "ops-metrics.py");
        Assert.Contains("STAMP = \"/var/lib/kingshot-ops/backup-ok\"", sender);
        Assert.Contains("\"User-Agent\"", sender); // Cloudflare refuses Python's default agent
        Assert.Contains(
            "*/5 * * * * root /opt/kingshot/ops-venv/bin/python /opt/kingshot/ops-metrics.py >> /var/log/kingshot-ops.log 2>&1",
            Read("deploy", "oracle", "install-ops-metrics.sh")
        );
    }
}
