using Kingshot_Utils.Paging;
using Kingshot_Utils.Settings;
using Kingshot_Utils.Traffic;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>The filter form as typed; <see cref="Range"/> is 24h, 7d, 30d, 90d or custom (then From/To, yyyy-MM-dd).</summary>
public sealed class TrafficFilterForm
{
    public string? Range { get; set; }
    public string? From { get; set; }
    public string? To { get; set; }
    public string? Ip { get; set; }
    public string? Path { get; set; }
    public string? Status { get; set; }
    public string? Country { get; set; }
    public long? User { get; set; }
    public string? Bot { get; set; }
    public bool Static { get; set; }
    public string? Method { get; set; }
    public string? Before { get; set; }
    public string? After { get; set; }

    /// <summary>Comma list of the ranked lists that are open (kind names, case-insensitive). Unknown names are ignored.</summary>
    public string? Open { get; set; }
}

public sealed record AdminTrafficPageModel(
    TrafficFilterForm Form,
    TrafficQuery Query,
    TrafficSummary Summary,
    KeysetPage<TrafficRow> Rows,
    IReadOnlyList<RouteLatency> Routes,
    SiteSettings Settings,
    string? Done,
    string? Error,
    bool Clamped,
    bool TooSlow,
    bool RoutesTooSlow
);
