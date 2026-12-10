namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>Reads docs/ops/flaky-tests.md: the tests the CI workflow may run a second time.</summary>
public static class FlakyList
{
    public const string RetriedHeading = "## Retried on CI";

    /// <summary>One row of the "Retried on CI" table.</summary>
    public sealed record Row(string Test, string FirstSeen, string Cause);

    /// <summary>The rows of the "Retried on CI" table; rows under any other heading are ignored. Throws on a malformed row.</summary>
    public static IReadOnlyList<Row> ParseRows(string markdown)
    {
        var rows = new List<Row>();
        var inSection = false;
        var headerSeen = false;
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                inSection = line == RetriedHeading;
                headerSeen = false;
                continue;
            }

            if (!inSection || !line.StartsWith('|'))
                continue;

            var cells = line.Trim('|').Split('|').Select(c => c.Trim()).ToArray();
            if (!headerSeen)
            {
                headerSeen = true; // the column names
                continue;
            }

            if (cells.All(c => c.Length > 0 && c.All(ch => ch is '-' or ':' or ' ')))
                continue; // the --- separator

            if (cells.Length != 5 || cells.Any(c => c.Length == 0))
                throw new FormatException($"Malformed row in the flaky list (want 5 filled columns): {line}");

            var test = cells[0];
            if (test.Length < 3 || test[0] != '`' || test[^1] != '`' || test.Contains(' '))
                throw new FormatException($"The test name must be one full name in backticks: {line}");

            rows.Add(new Row(test.Trim('`'), cells[1], cells[3]));
        }

        return rows;
    }

    /// <summary>The full names of the tests in the "Retried on CI" table.</summary>
    public static IReadOnlyList<string> Parse(string markdown) => ParseRows(markdown).Select(r => r.Test).ToList();
}
