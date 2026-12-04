using System.IO.Compression;
using System.Text;
using Kingshot_Utils.Features.BearHunt;

namespace Kingshot_Utils.Tests.BearHunt;

public class BearHuntImportTests
{
    [Fact]
    public void ParseText_reads_tabs_quotes_and_bom()
    {
        var csv = BearHuntImport.ParseText("﻿Name,Damage\r\n\"Doe, Ann\",\"1,200\"\r\n\r\nBo,5\n");
        Assert.Equal(3, csv.Count);
        Assert.Equal(["Name", "Damage"], csv[0]);
        Assert.Equal(["Doe, Ann", "1,200"], csv[1]);

        var pasted = BearHuntImport.ParseText("Ann\t1.2B\nBo\t350,000,000");
        Assert.Equal(["Ann", "1.2B"], pasted[0]);
        Assert.Equal(["Bo", "350,000,000"], pasted[1]);

        var semi = BearHuntImport.ParseText("Name;Damage\nAnn;12");
        Assert.Equal(["Ann", "12"], semi[1]);

        Assert.Throws<BearHuntImportException>(() => BearHuntImport.ParseText("a\nb\nc", maxRows: 2));
    }

    [Theory]
    [InlineData("1.2B", 1_200_000_000L)]
    [InlineData("350M", 350_000_000L)]
    [InlineData("12k", 12_000L)]
    [InlineData("2,5M", 2_500_000L)]
    [InlineData("350,000,000", 350_000_000L)]
    [InlineData("350 000 000", 350_000_000L)]
    [InlineData("٣٥٠", 350L)]
    [InlineData("0", 0L)]
    public void ParseAmount_reads_suffixes_separators_and_arabic_digits(string text, long expected) =>
        Assert.Equal(expected, BearHuntImport.ParseAmount(text));

    [Theory]
    [InlineData("x")]
    [InlineData("-5")]
    [InlineData("")]
    [InlineData("1.2.3M")]
    public void ParseAmount_refuses_garbage(string text) => Assert.Null(BearHuntImport.ParseAmount(text));

    [Fact]
    public void Guess_finds_columns_in_english_and_arabic()
    {
        var en = BearHuntImport.Guess([
            ["Rank", "Player", "Governor ID", "Damage", "Row", "Joined"],
        ]);
        Assert.Equal(new ImportMapping(1, 2, 3, 0, 4, 5, true), en);

        var ar = BearHuntImport.Guess([
            ["الاسم", "الضرر"],
        ]);
        Assert.Equal(new ImportMapping(0, null, 1, null, null, null, true), ar);

        var none = BearHuntImport.Guess([
            ["Ann", "5M"],
        ]);
        Assert.Equal(new ImportMapping(0, null, 1, null, null, null, false), none);
    }

    [Fact]
    public void Map_skips_blank_rows_and_marks_bad_numbers_invalid()
    {
        var grid = BearHuntImport.ParseText("Name,ID,Damage,Joined\nAnn,123,5M,yes\nBo,,abc,\n,,,\n,456,,no");
        var rows = BearHuntImport.Map(grid, BearHuntImport.Guess(grid));
        Assert.Equal(3, rows.Count);
        Assert.Equal(new ImportRow(2, "Ann", "123", 5_000_000, null, null, true, false), rows[0]);
        Assert.True(rows[1].Invalid);
        Assert.Equal(new ImportRow(4, null, "456", null, null, null, false, false), rows[2]);
    }

    [Fact]
    public void ParseXlsx_reads_shared_and_inline_strings()
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            Write(
                zip,
                "xl/sharedStrings.xml",
                """<sst xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><si><t>Name</t></si><si><t>Damage</t></si><si><r><t>An</t></r><r><t>n</t></r></si></sst>"""
            );
            Write(
                zip,
                "xl/worksheets/sheet1.xml",
                """
                <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>
                <row r="1"><c r="A1" t="s"><v>0</v></c><c r="B1" t="s"><v>1</v></c></row>
                <row r="2"><c r="A2" t="s"><v>2</v></c><c r="B2"><v>1500000</v></c></row>
                <row r="3"><c r="A3" t="inlineStr"><is><t>Bo</t></is></c><c r="C3"><v>7</v></c></row>
                </sheetData></worksheet>
                """
            );
        }

        ms.Position = 0;
        var grid = BearHuntImport.ParseXlsx(ms);
        Assert.Equal(3, grid.Count);
        Assert.Equal(["Name", "Damage"], grid[0]);
        Assert.Equal(["Ann", "1500000"], grid[1]);
        Assert.Equal(["Bo", "", "7"], grid[2]);

        Assert.Throws<BearHuntImportException>(() => BearHuntImport.ParseXlsx(new MemoryStream(Encoding.UTF8.GetBytes("not a zip"))));
    }

    [Fact]
    public void ToCsv_round_trips()
    {
        IReadOnlyList<string[]> grid =
        [
            ["Name", "Damage"],
            ["Doe, \"Ann\"", "1,200"],
            ["سارة", "5"],
        ];
        var back = BearHuntImport.ParseText(BearHuntImport.ToCsv(grid));
        Assert.Equal(grid, back);
    }

    private static void Write(ZipArchive zip, string path, string xml)
    {
        using var w = new StreamWriter(zip.CreateEntry(path).Open(), new UTF8Encoding(false));
        w.Write(xml);
    }
}
