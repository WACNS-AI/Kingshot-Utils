namespace Kingshot_Utils.TagHelpers;

/// <summary>What the sortable column heads (<c>kc-sort</c> and <c>k-sort-header</c>) share: the allowed values and the two-arrow icon.</summary>
internal static class SortHeaderRules
{
    /// <summary>Throws when <paramref name="kind"/> is not num or text, or <paramref name="first"/> is not ascending or descending (or null).</summary>
    public static void Validate(string kind, string? first, string kindAttribute, string firstAttribute)
    {
        if (kind is not ("num" or "text"))
            throw new InvalidOperationException($"{kindAttribute}=\"{kind}\" is not num or text.");
        if (first is not (null or "ascending" or "descending"))
            throw new InvalidOperationException($"{firstAttribute}=\"{first}\" is not ascending or descending.");
    }

    /// <summary>The two-arrow icon; <paramref name="prefix"/> is <c>kc</c> or <c>k</c>, and picks the class names.</summary>
    public static string Icon(string prefix) =>
        $"<svg class=\"{prefix}-sort-icon\" viewBox=\"0 0 10 14\" width=\"10\" height=\"14\" aria-hidden=\"true\" focusable=\"false\">"
        + $"<path class=\"{prefix}-sort-up\" d=\"M1.5 5.5 5 2l3.5 3.5\"/><path class=\"{prefix}-sort-down\" d=\"M1.5 8.5 5 12l3.5-3.5\"/></svg>";
}
