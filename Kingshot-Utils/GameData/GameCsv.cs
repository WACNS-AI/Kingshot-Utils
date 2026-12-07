using System.Text;

namespace Kingshot_Utils.GameData;

/// <summary>
/// CSV reading and writing for game tables: the first column is <c>row_key</c>, then one column per table column, UTF-8. Reading never evaluates
/// anything. Writing prefixes a text cell that starts with <c>=</c>, <c>+</c>, <c>-</c>, <c>@</c>, tab or return with an apostrophe, so a
/// spreadsheet shows it as text instead of running it (CSV injection); reading takes that apostrophe off again.
/// </summary>
public static class GameCsv
{
    public const string KeyColumn = "row_key";

    private static readonly char[] Dangerous = ['=', '+', '-', '@', '\t', '\r'];

    /// <summary>Splits the text into records of cells (RFC 4180: quoted cells may hold commas, quotes and line breaks). Returns null for a quote that is never closed. Blank lines are skipped; a leading byte order mark is ignored.</summary>
    public static List<(int Line, List<string> Cells)>? Parse(string text, int maxRecords)
    {
        var records = new List<(int, List<string>)>();
        if (text.Length > 0 && text[0] == '\uFEFF')
            text = text[1..];
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        var cellWasQuoted = false;
        var line = 1;
        var recordLine = 1;

        void EndRecord()
        {
            cells.Add(cell.ToString());
            cell.Clear();
            if (cells.Count > 1 || cells[0].Length > 0 || cellWasQuoted)
                records.Add((recordLine, cells));
            cells = [];
            cellWasQuoted = false;
        }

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
                {
                    if (c == '\n')
                        line++;
                    cell.Append(c);
                }
                continue;
            }

            switch (c)
            {
                case '"' when cell.Length == 0:
                    quoted = true;
                    cellWasQuoted = true;
                    break;
                case ',':
                    cells.Add(cell.ToString());
                    cell.Clear();
                    cellWasQuoted = false;
                    break;
                case '\r':
                    break;
                case '\n':
                    EndRecord();
                    line++;
                    recordLine = line;
                    if (records.Count > maxRecords)
                        return records;
                    break;
                default:
                    cell.Append(c);
                    break;
            }
        }

        if (quoted)
            return null;
        if (cell.Length > 0 || cells.Count > 0 || cellWasQuoted)
            EndRecord();
        return records;
    }

    /// <summary>The table as CSV: a header, then every row in order.</summary>
    public static string Write(GameTable table)
    {
        var sb = new StringBuilder();
        sb.Append(KeyColumn);
        foreach (var c in table.Columns)
            sb.Append(',').Append(Quote(c.Key));
        sb.Append("\r\n");
        foreach (var row in table.Rows)
        {
            sb.Append(Quote(Safe(row.RowKey)));
            foreach (var c in table.Columns)
            {
                var text = GameCells.Format(row, c.Key);
                // Numbers and yes/no are written by the site, never typed, so they stay as they are; only text can start a formula.
                sb.Append(',').Append(Quote(c.Type == GameColumnTypes.Text ? Safe(text) : text));
            }
            sb.Append("\r\n");
        }
        return sb.ToString();
    }

    /// <summary>Puts an apostrophe in front of a value a spreadsheet would run as a formula.</summary>
    public static string Safe(string value) => StartsDangerous(value.TrimStart('\'')) ? "'" + value : value;

    /// <summary>Undoes <see cref="Safe"/>: an apostrophe in front of a formula character is a marker, not part of the value.</summary>
    public static string Unsafe(string value) =>
        value.Length > 1 && value[0] == '\'' && StartsDangerous(value[1..].TrimStart('\'')) ? value[1..] : value;

    private static bool StartsDangerous(string value) => value.Length > 0 && Array.IndexOf(Dangerous, value[0]) >= 0;

    private static string Quote(string value) =>
        value.IndexOfAny([',', '"', '\n', '\r']) >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
