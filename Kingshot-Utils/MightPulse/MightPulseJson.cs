using System.Text.Json;
using System.Text.Json.Serialization;

namespace Kingshot_Utils.MightPulse;

/// <summary>The only serializer options used for MightPulse payloads.</summary>
public static class MightPulseJson
{
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };
}
