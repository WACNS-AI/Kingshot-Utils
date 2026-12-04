using Kingshot_Utils.Features.Access;

namespace Kingshot_Utils.Features.AdminSite;

public sealed record BannedAccount(long Id, string DisplayName, DateTime BannedUtc);

public sealed record AdminBlockingPageModel(
    IReadOnlyList<IpBlock> Blocks,
    IReadOnlyList<BannedAccount> Banned,
    string? Message,
    string? YourIp,
    string? Prefill,
    string? Done,
    string? Error
);
