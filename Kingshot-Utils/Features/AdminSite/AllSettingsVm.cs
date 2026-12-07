namespace Kingshot_Utils.Features.AdminSite;

/// <summary>One group of the All settings page: the settings that matched, as a comma list of keys for the group form.</summary>
public sealed record AllSettingsGroupVm(string Group, string Title, IReadOnlyList<string> Keys, int ModifiedCount);

/// <param name="Total">Every setting in the catalog (before the search), so an empty catalog can be told from an empty search.</param>
public sealed record AllSettingsVm(string Query, bool ModifiedOnly, int Total, IReadOnlyList<AllSettingsGroupVm> Groups);
