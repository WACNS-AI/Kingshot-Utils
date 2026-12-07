using Kingshot_Utils.GameData;

namespace Kingshot_Utils.Tests.GameData;

/// <summary>CSV reading and writing, the cell rules and the import check, with no database.</summary>
public sealed class GameCsvImportTests
{
    private static readonly GameColumn[] Columns =
    [
        new("n", GameColumnTypes.Long, Required: true),
        new("label", GameColumnTypes.Text),
        new("flag", GameColumnTypes.Bool),
        new("secs", GameColumnTypes.Seconds),
    ];

    private static GameTable Table(params (string Key, long N, string? Label, bool? Flag, long? Secs)[] rows) =>
        new GameTableDraft(
            "t", new Dictionary<string, string> { ["en"] = "T" }, null, Columns, null, null, null, null, 0,
            rows.Select(r => new GameRowDraft(r.Key, new Dictionary<string, object?> { ["n"] = r.N, ["label"] = r.Label, ["flag"] = r.Flag, ["secs"] = r.Secs })).ToList()).ToTable();

    [Fact]
    public void Parse_reads_quotes_commas_line_breaks_and_a_byte_order_mark()
    {
        var records = GameCsv.Parse("\uFEFFa,b\r\n\"x,1\",\"he said \"\"hi\"\"\"\r\n\"two\nlines\",z\r\n\r\n", 100)!;
        Assert.Equal(3, records.Count);
        Assert.Equal(["a", "b"], records[0].Cells);
        Assert.Equal(["x,1", "he said \"hi\""], records[1].Cells);
        Assert.Equal(["two\nlines", "z"], records[2].Cells);
        Assert.Equal(2, records[1].Line);
        Assert.Null(GameCsv.Parse("a,\"never closed", 100));
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+cmd")]
    [InlineData("-2+3")]
    [InlineData("@SUM(A1)")]
    [InlineData("\tx")]
    public void Export_prefixes_a_text_cell_that_a_spreadsheet_would_run_as_a_formula(string text)
    {
        var table = Table(("k", 1, text, null, null));
        var csv = GameCsv.Write(table);
        Assert.Contains(",'" + text.Replace("\t", "\t"), csv.Replace("\"", ""));
        Assert.DoesNotContain("," + text + ",", csv);
        // And a key that looks like a formula is guarded too.
        Assert.StartsWith("'=", GameCsv.Safe("=x"));
        Assert.Equal(text, GameCsv.Unsafe(GameCsv.Safe(text)));
    }

    [Fact]
    public void Export_leaves_numbers_as_they_are_and_round_trips_through_the_import_check()
    {
        var table = Table(("a", -5, "=evil", true, 30), ("b:2", 7, null, null, null));
        var csv = GameCsv.Write(table);
        Assert.StartsWith("row_key,n,label,flag,secs\r\n", csv);
        Assert.Contains("a,-5,'=evil,true,30", csv);
        var preview = GameImport.Plan(table, csv, 100);
        Assert.Null(preview.Error);
        Assert.All(preview.Rows, r => Assert.Equal(GameImportStatus.Unchanged, r.Status));
        Assert.Equal(2, preview.Rows.Count);
    }

    [Fact]
    public void Plan_counts_added_changed_unchanged_and_invalid_rows()
    {
        var table = Table(("a", 1, "x", null, null), ("b", 2, "y", null, null));
        var csv = "row_key,n,label,flag,secs\r\na,1,x,,\r\nb,3,y,,\r\nc,4,z,true,60\r\nd,oops,,,\r\ne,5,,maybe,-1\r\n";
        var p = GameImport.Plan(table, csv, 100);
        Assert.Equal((1, 1, 1, 2), (p.Count(GameImportStatus.Unchanged), p.Count(GameImportStatus.Changed), p.Count(GameImportStatus.Added), p.Count(GameImportStatus.Invalid)));
        Assert.False(p.CanApply);
        Assert.Null(p.Draft); // all or nothing: no draft while a row is invalid
        var bad = p.Rows.Where(r => r.Status == GameImportStatus.Invalid).ToList();
        Assert.Equal("NotLong", bad[0].Errors.Single().Code);
        Assert.Equal(["NotBool", "Negative"], bad[1].Errors.Select(e => e.Code));
    }

    [Fact]
    public void Plan_merges_valid_rows_keeps_the_rest_and_matches_keys_without_regard_to_case()
    {
        var table = Table(("Alpha", 1, null, null, null), ("beta", 2, null, null, null));
        var p = GameImport.Plan(table, "row_key,n,label,flag,secs\r\nALPHA,9,,,\r\ngamma,3,,,\r\n", 100);
        Assert.True(p.CanApply);
        Assert.Equal([GameImportStatus.Changed, GameImportStatus.Added], p.Rows.Select(r => r.Status));
        Assert.Equal(["ALPHA", "beta", "gamma"], p.Draft!.Rows.Select(r => r.RowKey));
        Assert.Equal(9L, p.Draft.Rows[0].Data["n"]);
    }

    [Fact]
    public void Plan_refuses_a_duplicate_key_even_when_only_the_case_differs()
    {
        var p = GameImport.Plan(Table(), "row_key,n,label,flag,secs\r\na,1,,,\r\nA,2,,,\r\n", 100);
        Assert.Equal("DuplicateKey", p.Rows[1].Errors.Single().Code);
        Assert.False(p.CanApply);
    }

    [Theory]
    [InlineData("", "Empty", null)]
    [InlineData("n,label,flag,secs\r\n1,,,\r\n", "NoKeyColumn", null)]
    [InlineData("row_key,n,label,flag\r\na,1,,\r\n", "MissingColumn", "secs")]
    [InlineData("row_key,n,label,flag,secs,extra\r\na,1,,,,\r\n", "UnknownColumn", "extra")]
    [InlineData("row_key,n,n,label,flag,secs\r\n", "DuplicateColumn", "n")]
    [InlineData("row_key,n,label,flag,secs\r\n\"a,1\r\n", "BadQuote", null)]
    public void Plan_refuses_a_file_whose_header_is_wrong(string csv, string error, string? detail)
    {
        var p = GameImport.Plan(Table(), csv, 100);
        Assert.Equal((error, detail), (p.Error, p.ErrorDetail));
        Assert.False(p.CanApply);
    }

    [Fact]
    public void Plan_refuses_more_rows_than_the_limit()
    {
        var csv = "row_key,n,label,flag,secs\r\n" + string.Concat(Enumerable.Range(1, 12).Select(i => $"k{i},{i},,,\r\n"));
        Assert.Equal("TooManyRows", GameImport.Plan(Table(), csv, 10).Error);
        Assert.Null(GameImport.Plan(Table(), csv, 12).Error);
    }

    [Fact]
    public void A_required_column_cannot_be_left_empty_and_numbers_have_no_separators()
    {
        var p = GameImport.Plan(Table(), "row_key,n,label,flag,secs\r\na,,,,\r\nb,1 000,,,\r\nc,1000,,yes,5\r\n", 100);
        Assert.Equal("Required", p.Rows[0].Errors.Single().Code);
        Assert.Equal("NotLong", p.Rows[1].Errors.Single().Code);
        Assert.Equal(GameImportStatus.Added, p.Rows[2].Status);
    }

    [Theory]
    [InlineData("'=SUM(1)")]
    [InlineData("''+x")]
    [InlineData("'plain")]
    [InlineData("=x")]
    public void A_value_with_a_literal_apostrophe_survives_export_and_import(string text)
    {
        Assert.Equal(text, GameCsv.Unsafe(GameCsv.Safe(text)));
        var table = Table((text, 1, text, null, null));
        var preview = GameImport.Plan(table, GameCsv.Write(table), 100);
        Assert.Equal(GameImportStatus.Unchanged, Assert.Single(preview.Rows).Status);
    }
}
