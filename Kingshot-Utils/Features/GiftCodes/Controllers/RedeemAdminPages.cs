
namespace Kingshot_Utils.Features.GiftCodes.Controllers;

/// <summary>What the four redeem pages share: the codes a notice may carry and the addresses of the pages.</summary>
public static class RedeemAdminPages
{
    public const string Queue = "/admin/gift-redeem";
    public const string Proxies = "/admin/gift-redeem/proxies";
    public const string Exits = "/admin/gift-redeem/exits";
    public const string Limits = "/admin/gift-redeem/limits";

    /// <summary>The done codes a page may show (anything else in the address is ignored).</summary>
    public static readonly string[] DoneCodes =
    [
        "saved",
        "paused",
        "resumed",
        "player-paused",
        "player-resumed",
        "player-removed",
        "roster",
        "players-added",
        "sync-added",
        "sync-removed",
        "synced",
        "proxies-checked",
        "proxies-pruned",
        "proxy-removed",
        "proxies-cleared",
        "proxies-started",
    ];

    /// <summary>The error codes a page may show (anything else in the address is ignored).</summary>
    public static readonly string[] ErrorCodes =
    [
        "missing",
        "alliance-invalid",
        "roster-failed",
        "players-missing",
        "players-too-many",
        "proxies-missing",
        "proxies-too-big",
        "proxies-file",
        "proxies-busy",
        "proxies-url",
    ];

    /// <summary>The done codes that belong to the Proxies page (an old address that carries one is sent there).</summary>
    public static readonly string[] ProxyDoneCodes = ["proxies-checked", "proxies-pruned", "proxy-removed", "proxies-cleared", "proxies-started"];

    /// <summary>The error codes that belong to the Proxies page.</summary>
    public static readonly string[] ProxyErrorCodes = ["proxies-missing", "proxies-too-big", "proxies-file", "proxies-busy", "proxies-url"];

    public static string? Digits(string? v) => v is { Length: <= 12 } && v.All(char.IsAsciiDigit) ? v : null;

    public static RedeemNotices Notices(string? done, string? error, string? n, string? k, string? x) =>
        new(ErrorCodes.Where(c => c == error).ToList(), DoneCodes.FirstOrDefault(c => c == done), Digits(n), Digits(k), Digits(x));
}
