namespace Kingshot_Utils.Features.AdminSite;

/// <summary>The one-line status an admin page puts in the header. Tone is one of ok, warn, bad, info.</summary>
public sealed record AdminHeadStatus(string Text, string Tone)
{
    public const string ViewDataKey = "AdminHeadStatus";
}
