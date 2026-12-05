namespace Kingshot_Utils.Admin;

/// <summary>The ViewData keys an owner page may set for <c>_AdminLayout</c>; every one is optional.</summary>
public static class AdminShellKeys
{
    /// <summary>The owner section id to mark in the menu (a string); without it the id is found from the path.</summary>
    public const string Section = "AdminSection";

    /// <summary>A "done" flash: a <c>(code, resource key)</c> tuple of strings. The code is the marker (<c>data-admin-done</c>) tests and scripts read.</summary>
    public const string Done = "AdminDone";
}
