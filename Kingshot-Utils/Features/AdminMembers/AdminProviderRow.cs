using Kingshot_Utils.Accounts;

namespace Kingshot_Utils.Features.AdminMembers;

public sealed record AdminProviderRow(AuthProviderConfig Config, string RedirectUrl, int OnlyReachable);
