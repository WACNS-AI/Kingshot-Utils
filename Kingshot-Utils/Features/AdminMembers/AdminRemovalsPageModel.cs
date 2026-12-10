using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Features.Input;
using Kingshot_Utils.Features.SitePages;

namespace Kingshot_Utils.Features.AdminMembers;

/// <summary>The opt-out rules the owner edits on the Removals page (catalog keys <c>privacy.auto_accept_verified</c>, <c>privacy.auto_accept_methods</c>, <c>privacy.surface.board</c>, <c>privacy.surface.roster</c>).</summary>
public sealed record AdminPrivacyRules(bool AutoAccept, IReadOnlyList<string> Methods, string Board, string Roster);

public sealed record AdminRemovalsPageModel(
    IReadOnlyList<RemovalRequest> Pending,
    IReadOnlyList<PlayerRemoval> Removed,
    string? Done,
    string? Error,
    AdminPrivacyRules? Rules = null,
    IReadOnlyList<DecidedRequest>? Decided = null,
    int NoteMaxLength = 300
);
