using System.Globalization;
using System.Reflection;

namespace Kingshot_Utils.Tests.Infrastructure;

public class FlakyListTests
{
    private const string Header = "| Test | First seen | What happened | Cause | Status |\n| --- | --- | --- | --- | --- |\n";

    private static string Doc(string retried, string fixedRows = "") =>
        $"# T\n\n## How to read this\n\ntext\n\n## Retried on CI\n\n{Header}{retried}\n## Fixed\n\n{Header}{fixedRows}";

    private static string Row(string test, string cause = "known: x") => $"| `{test}` | 2026-12-10 | failed | {cause} | open |\n";

    [Fact]
    public void An_empty_table_has_no_names() => Assert.Empty(FlakyList.Parse(Doc("")));

    [Fact]
    public void Names_come_from_the_retried_table_only()
    {
        var names = FlakyList.Parse(Doc(Row("A.B.C") + Row("A.B.D"), Row("X.Y.Z")));
        Assert.Equal(["A.B.C", "A.B.D"], names);
    }

    [Theory]
    [InlineData("| `A.B` | 2026-12-10 | failed | known: x |\n")] // four columns
    [InlineData("| A.B | 2026-12-10 | failed | known: x | open |\n")] // no backticks
    [InlineData("| `A.B` |  | failed | known: x | open |\n")] // empty cell
    [InlineData("| `A B` | 2026-12-10 | failed | known: x | open |\n")] // not one name
    public void A_malformed_row_is_rejected(string row) => Assert.Throws<FormatException>(() => FlakyList.Parse(Doc(row)));

    private static string FilePath => Path.Combine(AppContext.BaseDirectory, "flaky-tests.md");

    [Fact]
    public void The_real_list_is_well_formed_and_every_test_in_it_exists()
    {
        var rows = FlakyList.ParseRows(File.ReadAllText(FilePath));
        Assert.True(rows.Count <= 15, "More than 15 flaky tests: fix some before listing more.");

        var methods = typeof(FlakyListTests)
            .Assembly.GetTypes()
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => $"{t.FullName}.{m.Name}"))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var row in rows)
        {
            Assert.True(
                DateOnly.TryParseExact(row.FirstSeen, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
                $"{row.Test}: first seen must be a date like 2026-12-10"
            );
            Assert.Matches(@"^(known|suspected|unknown)\b", row.Cause);
            // A theory is listed by its method name, so the data rows do not have to be spelled out.
            Assert.True(methods.Contains(row.Test), $"{row.Test} is not a test in this assembly");
        }
    }
}
