namespace Kingshot_Utils.MightPulse;

/// <summary>Bound from configuration section "MightPulse". The ApiKey is a secret (never log or render it) and is read only
/// by the one-time importer into the encrypted key store; calls use the stored keys.</summary>
public sealed class MightPulseOptions
{
    public const string SectionName = "MightPulse";

    public string BaseUrl { get; set; } = "https://api.mightpulse.com/v1";
    public string? ApiKey { get; set; }
    public TimeSpan Timeout { get; set; } = TimeSpan.FromSeconds(75);
}
