namespace Kingshot_Utils.Admin;

public static class AdminAuth
{
    /// <summary>Cookie authentication scheme for the owner.</summary>
    public const string Scheme = "Admin";

    /// <summary>Authorization policy: an authenticated owner cookie.</summary>
    public const string OwnerPolicy = "Owner";

    public const string LoginPath = "/admin/login";
}
