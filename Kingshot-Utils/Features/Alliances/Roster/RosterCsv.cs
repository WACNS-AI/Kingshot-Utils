using System.Globalization;
using System.Text;

namespace Kingshot_Utils.Features.Alliances.Roster;

/// <summary>
/// The roster as CSV (spec S4 §4.6). Columns: governor id, name, rank, power, kills, town centre level, best troop tier, 7-day power change.
/// Never shield, burn or location. The rows come in the order given (the roster's sort), opted-out members are the caller's to drop. A text cell
/// that starts with <c>=</c>, <c>+</c>, <c>-</c> or <c>@</c> (or a tab or return) is prefixed with an apostrophe so a spreadsheet never runs it as a formula.
/// </summary>
public static class RosterCsv
{
    public const string Header = "governor_id,name,rank,power,kills,tc_level,best_troop_tier,power_change_7d";

    public static string Build(IEnumerable<AllianceMemberVm> rows, bool includeTier)
    {
        var sb = new StringBuilder("\uFEFF");
        sb.Append(includeTier ? Header : Header.Replace(",best_troop_tier", "", StringComparison.Ordinal)).Append("\r\n");
        foreach (var m in rows)
        {
            var cells = new List<string>
            {
                Cell(m.GovernorId),
                Cell(m.NickName),
                Cell(m.AllianceRankLabel),
                Num(m.Power),
                Num(m.Kills),
                Num(m.TownCenterLevel),
            };
            if (includeTier)
                cells.Add(Num(m.BestTier));
            cells.Add(Num(m.Delta7));
            sb.Append(string.Join(',', cells)).Append("\r\n");
        }

        return sb.ToString();
    }

    private static string Num(long? n) => n?.ToString(CultureInfo.InvariantCulture) ?? "";

    /// <summary>A text cell: formula guard, then quoted when it holds a comma, quote or line break.</summary>
    public static string Cell(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return "";
        if (text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            text = "'" + text;
        return text.AsSpan().IndexOfAny(",\"\r\n") >= 0 ? "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : text;
    }

    /// <summary>A file name that is safe in a header: letters and digits kept, everything else an underscore.</summary>
    public static string FileName(int kid, string tag)
    {
        var safe = new string(tag.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
        return $"alliance-{kid.ToString(CultureInfo.InvariantCulture)}-{safe}-roster.csv";
    }
}
