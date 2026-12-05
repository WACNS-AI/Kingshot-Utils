namespace Kingshot_Utils.Features.AdminData;

/// <summary>The owner's colour page for one alliance. <paramref name="Hue"/> is what the field shows (the saved hue, or what was typed).</summary>
public sealed record AdminAllianceAccentPageModel(int Kid, string Tag, string? Hue, bool Invalid, bool Saved);
