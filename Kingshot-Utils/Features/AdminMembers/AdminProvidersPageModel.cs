using Kingshot_Utils.Features.Accounts;

namespace Kingshot_Utils.Features.AdminMembers;

public sealed record AdminProvidersPageModel(
    IReadOnlyList<AdminProviderRow> Providers,
    IReadOnlyList<string> Errors,
    string? ErrorProvider,
    string? Done
);
