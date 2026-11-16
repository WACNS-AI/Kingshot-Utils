namespace Kingshot_Utils.Data;

/// <summary>
/// Makes user text safe to put inside a SQL <c>LIKE</c> pattern, so <c>%</c> and <c>_</c> in a search box match
/// themselves instead of acting as wildcards. Put <see cref="EscapeClause"/> after the <c>LIKE</c> so the escape
/// character is stated rather than left to the server's default. The value still goes in as a parameter.
/// </summary>
internal static class SqlLike
{
    /// <summary>The SQL that follows a <c>LIKE @pattern</c>: <c>ESCAPE '\\'</c>, a single backslash once MySQL reads the literal.</summary>
    public const string EscapeClause = @"ESCAPE '\\'";

    /// <summary>Escapes <c>\</c>, <c>%</c> and <c>_</c> with a backslash.</summary>
    public static string Escape(string s) => s.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
}
