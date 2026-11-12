namespace Kingshot_Utils.Features;

/// <summary>A "which kingdom" form that submits to <c>Action</c> as <c>kid</c>.</summary>
public sealed record KingdomGoFormVm(string Action, string TitleKey, string? Value, bool Invalid);
