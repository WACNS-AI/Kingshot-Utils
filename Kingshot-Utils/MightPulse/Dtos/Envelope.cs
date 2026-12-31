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

    /// <summary>The <c>refresh</c> values that mean new data is coming; every other one is final for this copy.</summary>
    internal static readonly IReadOnlyList<string> RunningStates = ["queued", "running"];

    /// <summary>Whether an update of this copy is on its way at MightPulse. Without a <c>refresh</c> value an older copy is taken to be updating.</summary>
    internal static bool IsUpdateOnItsWay(string? refresh, bool? fresh) => refresh is null ? fresh == false : RunningStates.Contains(refresh);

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
