namespace Kingshot_Utils.Components;

/// <summary>An avatar: the image <see cref="Url"/> (null shows initials from <see cref="Name"/>) at <see cref="Size"/> pixels.</summary>
public sealed record KAvatarVm(string? Url, string Name, int Size);
