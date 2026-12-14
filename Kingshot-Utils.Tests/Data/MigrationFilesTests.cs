using System.Text.RegularExpressions;
using Kingshot_Utils.Data;

namespace Kingshot_Utils.Tests.Data;

// Guards the embedded migration files themselves (no database): a file the runner or the test helpers would skip silently,
// or two files sharing a number, must fail here. scripts/ci/check-migration-numbers.py checks the same rules against git.
public partial class MigrationFilesTests
{
    [GeneratedRegex(@"\.Data\.Migrations\.\d{4}_[a-z0-9_]+\.sql$")]
    private static partial Regex WellFormedResource();

    [GeneratedRegex(@"\.Data\.Migrations\.(?<number>\d{4})_")]
    private static partial Regex NumberOfResource();

    private static string[] MigrationResources() =>
        typeof(MigrationRunner)
            .Assembly.GetManifestResourceNames()
            .Where(r => r.Contains(".Data.Migrations.", StringComparison.Ordinal) && r.EndsWith(".sql", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();

    [Fact]
    public void Every_migration_file_is_named_NNNN_slug_sql()
    {
        var resources = MigrationResources();
        Assert.NotEmpty(resources);

        var bad = resources.Where(r => !WellFormedResource().IsMatch(r)).ToArray();

        Assert.True(
            bad.Length == 0,
            "Migration files that do not match NNNN_slug.sql (the runner would skip them): " + string.Join(", ", bad)
        );
    }

    [Fact]
    public void Migration_numbers_are_unique()
    {
        var byNumber = MigrationResources()
            .Select(r => (Resource: r, Match: NumberOfResource().Match(r)))
            .Where(x => x.Match.Success)
            .GroupBy(x => x.Match.Groups["number"].Value, StringComparer.Ordinal)
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key}: {string.Join(" and ", g.Select(x => x.Resource))}")
            .ToArray();

        Assert.True(
            byNumber.Length == 0,
            "Two migrations share a number (schema_migrations would reject the second): " + string.Join("; ", byNumber)
        );
    }
}
