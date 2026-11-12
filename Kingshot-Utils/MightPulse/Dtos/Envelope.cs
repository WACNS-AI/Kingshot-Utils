using System.Text.Json.Serialization;

namespace Kingshot_Utils.MightPulse.Dtos;

/// <summary>
/// Fields every MightPulse entity response carries. Note: <c>cached_at</c> is a Unix epoch in
/// fractional seconds (not an ISO string), so it is a double; use <see cref="CachedAtUtc"/>.
/// </summary>
public record Envelope
{
    public bool? Ok { get; init; }
    public bool? Fresh { get; init; }
    public double? CachedAt { get; init; }
    public int? AgeSeconds { get; init; }
    public string? Refresh { get; init; }
    public int? RetryAfter { get; init; }
    public bool? Pending { get; init; }

    [JsonIgnore]
    public DateTime? CachedAtUtc => CachedAt is { } s ? DateTime.UnixEpoch.AddSeconds(s) : null;
}

/// <summary>Error body, e.g. 404: {"ok":false,"error":"player_not_found"}.</summary>
public record ApiErrorDto
{
    public bool? Ok { get; init; }
    public string? Error { get; init; }
    public string? Message { get; init; }
    public int? RetryAfter { get; init; }
}
