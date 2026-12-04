using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace Kingshot_Utils.Features.BearHunt;

/// <summary>A file the importer could not read (not a spreadsheet, a legacy .xls, too many rows).</summary>
public sealed class BearHuntImportException(string code) : Exception(code)
{
    /// <summary>Resource suffix of the message: <c>Admin.BearHunt.ImportError.&lt;Code&gt;</c>.</summary>
    public string Code { get; } = code;
}

/// <summary>Which column holds which field; null means not imported. <see cref="HeaderRow"/>: the first row is headings.</summary>
public sealed record ImportMapping(int? Name, int? GovernorId, int? Damage, int? Rank, int? Row, int? Joined, bool HeaderRow)
{
    public static readonly IReadOnlyList<string> Fields = ["Name", "GovernorId", "Damage", "Rank", "Row", "Joined"];

    public int? Column(string field) =>
        field switch
        {
            "Name" => Name,
            "GovernorId" => GovernorId,
            "Damage" => Damage,
            "Rank" => Rank,
            "Row" => Row,
            "Joined" => Joined,
            _ => null,
        };
}

/// <summary>One mapped row. <see cref="Line"/> is 1-based in the file. Invalid: a mapped cell that did not parse, or no name and no ID.</summary>
public sealed record ImportRow(int Line, string? Name, string? GovernorId, long? Damage, int? Rank, int? Row, bool? Joined, bool Invalid);

/// <summary>
/// Reads Bear Hunt results from CSV, TSV (cells pasted from a spreadsheet) or .xlsx, guesses the columns from the
/// headings (English and Arabic), and maps rows to <see cref="ImportRow"/>. Pure: no database, no web.
/// </summary>
public static class BearHuntImport
{
    public const int MaxCell = 200;
    private const long MaxXmlBytes = 20 * 1024 * 1024;

    // ------------------------------------------------------------------ text --

    /// <summary>
    /// Parses delimited text. The delimiter is a tab when the first line has one (pasted cells), else ';' when it
    /// outnumbers ',' there, else ','. Quotes follow RFC 4180. Blank lines are dropped; a leading BOM is ignored.
    /// </summary>
    public static IReadOnlyList<string[]> ParseText(string? text, int maxRows = int.MaxValue)
    {
        if (string.IsNullOrEmpty(text))
            return [];
        text = text.TrimStart('﻿');
        var firstLine = text.Split('\n', 2)[0];
        var delimiter =
            firstLine.Contains('\t') ? '\t'
            : firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';'
            : ',';

        var rows = new List<string[]>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        cell.Append('"');
                        i++;
                    }
                    else
                        quoted = false;
                }
                else
                    cell.Append(c);
                continue;
            }

            if (c == '"' && cell.Length == 0)
                quoted = true;
            else if (c == delimiter)
                EndCell();
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                EndRow();
            }
            else
                cell.Append(c);
        }

        EndRow();
        return rows;

        void EndCell()
        {
            row.Add(Clean(cell.ToString()));
            cell.Clear();
        }

        void EndRow()
        {
            EndCell();
            if (row.Any(v => v.Length > 0))
            {
                if (rows.Count >= maxRows)
                    throw new BearHuntImportException("TooManyRows");
                rows.Add([.. row]);
            }

            row.Clear();
        }
    }

    /// <summary>Writes a grid back as comma-separated text, quoting where needed, so the preview can carry it.</summary>
    public static string ToCsv(IReadOnlyList<string[]> grid)
    {
        var sb = new StringBuilder();
        foreach (var r in grid)
        {
            for (var i = 0; i < r.Length; i++)
            {
                if (i > 0)
                    sb.Append(',');
                var v = r[i].Replace('\t', ' '); // a tab in a cell would make the first line look pasted
                if (v.IndexOfAny([',', '"', '\n', '\r', '\t', ';']) >= 0)
                    sb.Append('"').Append(v.Replace("\"", "\"\"")).Append('"');
                else
                    sb.Append(v);
            }

            sb.Append('\n');
        }

        return sb.ToString();
    }

    // ------------------------------------------------------------------ xlsx --

    /// <summary>Reads the first worksheet of an .xlsx file. Legacy .xls and anything that is not a spreadsheet throw.</summary>
    public static IReadOnlyList<string[]> ParseXlsx(Stream stream, int maxRows = int.MaxValue)
    {
        ZipArchive zip;
        try
        {
            zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        }
        catch (InvalidDataException)
        {
            throw new BearHuntImportException("NotSpreadsheet");
        }

        using (zip)
        {
            try
            {
                var shared = new List<string>();
                if (zip.GetEntry("xl/sharedStrings.xml") is { } ss)
                {
                    XNamespace n = Ns(ss);
                    foreach (var si in Load(ss).Root!.Elements(n + "si"))
                        shared.Add(string.Concat(si.Descendants(n + "t").Select(t => t.Value)));
                }

                var sheet =
                    zip.GetEntry("xl/worksheets/sheet1.xml")
                    ?? zip.Entries.Where(e =>
                            e.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal)
                            && e.FullName.EndsWith(".xml", StringComparison.Ordinal)
                        )
                        .OrderBy(e => e.FullName, StringComparer.Ordinal)
                        .FirstOrDefault()
                    ?? throw new BearHuntImportException("NotSpreadsheet");

                var doc = Load(sheet);
                XNamespace ns = doc.Root!.Name.Namespace;
                var rows = new List<string[]>();
                foreach (var r in doc.Root.Descendants(ns + "row"))
                {
                    var cells = new SortedDictionary<int, string>();
                    var next = 0;
                    foreach (var c in r.Elements(ns + "c"))
                    {
                        var col = ColumnIndex((string?)c.Attribute("r")) ?? next;
                        next = col + 1;
                        var type = (string?)c.Attribute("t");
                        var v = c.Element(ns + "v")?.Value;
                        var value = type switch
                        {
                            "s" when int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < shared.Count =>
                                shared[i],
                            "inlineStr" => string.Concat(c.Descendants(ns + "t").Select(t => t.Value)),
                            "b" => v == "1" ? "TRUE" : "FALSE",
                            _ => v ?? "",
                        };
                        cells[col] = Clean(value);
                    }

                    if (cells.Count == 0 || cells.Values.All(v => v.Length == 0))
                        continue;
                    if (rows.Count >= maxRows)
                        throw new BearHuntImportException("TooManyRows");
                    var width = Math.Min(cells.Keys.Max() + 1, 64);
                    rows.Add(Enumerable.Range(0, width).Select(i => cells.GetValueOrDefault(i, "")).ToArray());
                }

                return rows;
            }
            catch (System.Xml.XmlException)
            {
                throw new BearHuntImportException("NotSpreadsheet");
            }
        }

        static XNamespace Ns(ZipArchiveEntry e) => Load(e).Root!.Name.Namespace;

        static XDocument Load(ZipArchiveEntry e)
        {
            if (e.Length > MaxXmlBytes)
                throw new BearHuntImportException("TooLarge");
            using var s = e.Open();
            return XDocument.Load(s);
        }
    }

    /// <summary>"B12" → 1 (0-based column). Null when the reference is missing or malformed.</summary>
    internal static int? ColumnIndex(string? reference)
    {
        if (string.IsNullOrEmpty(reference))
            return null;
        var col = 0;
        var letters = 0;
        foreach (var ch in reference)
        {
            if (ch is >= 'A' and <= 'Z')
            {
                col = col * 26 + (ch - 'A' + 1);
                letters++;
            }
            else
                break;
        }

        return letters is 0 or > 3 ? null : col - 1;
    }

    // ------------------------------------------------------------------ mapping --

    private static readonly (string Field, string[] Words)[] Synonyms =
    [
        (
            "GovernorId",
            ["governor id", "governorid", "gov id", "player id", "id", "gid", "fid", "uid", "المعرف", "معرف", "الآيدي", "رقم اللاعب"]
        ),
        ("Name", ["name", "player", "nickname", "nick", "governor", "member", "الاسم", "اسم", "اللاعب", "العضو"]),
        ("Damage", ["damage", "dmg", "damage dealt", "total damage", "الضرر", "ضرر"]),
        ("Rank", ["rank", "#", "ranking", "place", "position", "الترتيب", "المركز"]),
        ("Row", ["row", "line", "rally row", "الصف", "صف"]),
        ("Joined", ["joined", "attended", "attendance", "present", "حضر", "الحضور", "شارك"]),
    ];

    /// <summary>Guesses the columns from a heading row. HeaderRow is true when at least one heading was recognized.</summary>
    public static ImportMapping Guess(IReadOnlyList<string[]> grid)
    {
        var header = grid.Count > 0 ? grid[0] : [];
        var found = new Dictionary<string, int>();
        foreach (var (field, words) in Synonyms)
        {
            for (var i = 0; i < header.Length; i++)
            {
                var h = header[i].Trim().ToLowerInvariant();
                if (found.ContainsValue(i) || !words.Contains(h))
                    continue;
                found[field] = i;
                break;
            }
        }

        if (found.Count > 0)
            return new ImportMapping(
                found.TryGetValue("Name", out var n) ? n : null,
                found.TryGetValue("GovernorId", out var g) ? g : null,
                found.TryGetValue("Damage", out var d) ? d : null,
                found.TryGetValue("Rank", out var r) ? r : null,
                found.TryGetValue("Row", out var w) ? w : null,
                found.TryGetValue("Joined", out var j) ? j : null,
                true
            );

        // No headings: the usual result sheet is name, damage.
        var width = header.Length;
        return new ImportMapping(width > 0 ? 0 : null, null, width > 1 ? 1 : null, null, null, null, false);
    }

    /// <summary>Maps every data row. A row without a name and an ID is skipped when it is otherwise blank, else marked invalid.</summary>
    public static IReadOnlyList<ImportRow> Map(IReadOnlyList<string[]> grid, ImportMapping m)
    {
        var result = new List<ImportRow>();
        for (var i = m.HeaderRow ? 1 : 0; i < grid.Count; i++)
        {
            var r = grid[i];
            string? Cell(int? col) => col is { } c && c >= 0 && c < r.Length && r[c].Length > 0 ? r[c] : null;

            var invalid = false;
            var name = Cell(m.Name);
            if (name is { Length: > 64 })
                name = name[..64];
            var gid = Cell(m.GovernorId);
            if (gid is not null)
            {
                gid = Digits(gid);
                if (gid is null || gid.Length is < 1 or > 20)
                {
                    invalid = true;
                    gid = null;
                }
            }

            var damageText = Cell(m.Damage);
            var damage = ParseAmount(damageText);
            invalid |= damageText is not null && damage is null;
            var rankText = Cell(m.Rank);
            var rank = ParseSmall(rankText);
            invalid |= rankText is not null && rank is null;
            var rowText = Cell(m.Row);
            var row = ParseSmall(rowText);
            invalid |= rowText is not null && row is null;
            var joinedText = Cell(m.Joined);
            var joined = ParseYesNo(joinedText);
            invalid |= joinedText is not null && joined is null;

            if (name is null && gid is null)
            {
                if (r.All(v => v.Length == 0))
                    continue;
                invalid = true;
            }

            result.Add(new ImportRow(i + 1, name, gid, damage, rank, row, joined, invalid));
        }

        return result;
    }

    // ------------------------------------------------------------------ values --

    /// <summary>
    /// Reads an amount as typed or exported: "1.2B", "350M", "12k", "350,000,000", "350 000 000", Arabic-Indic digits.
    /// With a suffix (K, M, B, T) a decimal point or comma is a decimal; without one every separator is a thousands
    /// separator. Null when it is not a non-negative amount.
    /// </summary>
    public static long? ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return null;
        var s = NormalizeDigits(text.Trim()).Replace(" ", "").Replace(" ", "").Replace("_", "");
        long multiplier = 1;
        if (s.Length > 0)
        {
            multiplier = char.ToUpperInvariant(s[^1]) switch
            {
                'K' => 1_000L,
                'M' => 1_000_000L,
                'B' or 'G' => 1_000_000_000L,
                'T' => 1_000_000_000_000L,
                _ => 1,
            };
            if (multiplier > 1)
                s = s[..^1];
        }

        if (multiplier > 1)
        {
            s = s.Replace(',', '.').Replace('٫', '.');
            if (!decimal.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d))
                return null;
            return d * multiplier > long.MaxValue ? null : (long)Math.Round(d * multiplier);
        }

        s = s.Replace(",", "").Replace(".", "").Replace("٬", "").Replace("٫", "").Replace("'", "");
        return s.Length is > 0 and <= 18 && s.All(char.IsAsciiDigit) ? long.Parse(s, CultureInfo.InvariantCulture) : null;
    }

    /// <summary>Joined / attended answers in English and Arabic; null when the answer is not recognized.</summary>
    public static bool? ParseYesNo(string? text)
    {
        var s = text?.Trim().ToLowerInvariant();
        return s switch
        {
            "1" or "y" or "yes" or "true" or "x" or "✓" or "✔" or "joined" or "attended" or "present" or "نعم" or "حضر" => true,
            "0" or "n" or "no" or "false" or "no-show" or "no show" or "absent" or "missed" or "لا" or "غاب" or "غائب" => false,
            _ => null,
        };
    }

    private static int? ParseSmall(string? text)
    {
        var s = text is null ? null : NormalizeDigits(text.Trim()).TrimStart('#');
        return s is { Length: > 0 and <= 6 } && s.All(char.IsAsciiDigit) ? int.Parse(s, CultureInfo.InvariantCulture) : null;
    }

    private static string? Digits(string text)
    {
        var s = NormalizeDigits(text.Trim());
        return s.Length > 0 && s.All(char.IsAsciiDigit) ? s : null;
    }

    /// <summary>Arabic-Indic (U+0660–0669) and Eastern Arabic-Indic (U+06F0–06F9) digits to ASCII.</summary>
    private static string NormalizeDigits(string s)
    {
        if (!s.Any(c => c is >= '٠' and <= '٩' or >= '۰' and <= '۹'))
            return s;
        var chars = s.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (chars[i] is >= '٠' and <= '٩')
                chars[i] = (char)('0' + chars[i] - '٠');
            else if (chars[i] is >= '۰' and <= '۹')
                chars[i] = (char)('0' + chars[i] - '۰');
        }

        return new string(chars);
    }

    private static string Clean(string v)
    {
        v = v.Trim();
        return v.Length > MaxCell ? v[..MaxCell] : v;
    }
}
