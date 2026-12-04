using System.Globalization;
using Kingshot_Utils.Features.GiftCodes.Redeem;

namespace Kingshot_Utils.Features.GiftCodes.Controllers;

/// <summary>
/// The registered-ID list's filters on Admin → Auto-redeem, read from the query string (<c>pq</c>, <c>ps</c>,
/// <c>psrc</c>, <c>pp</c>). Unknown values are dropped, so a stale or hand-typed link shows the whole list.
/// </summary>
public sealed record PlayerListFilter(string? Q, string? State, string? Source, int Page)
{
    public const int MaxQuery = 64;
    public static readonly IReadOnlyList<string> States = ["active", "paused"];
    public static readonly IReadOnlyList<string> Sources = ["self", "owner", "sync"];

    public static readonly PlayerListFilter None = new(null, null, null, 1);

    /// <summary>Any filter set (the page number alone does not count).</summary>
    public bool Any => Q is not null || State is not null || Source is not null;

    public bool? Paused =>
        State switch
        {
            "paused" => true,
            "active" => false,
            _ => null,
        };

    public static PlayerListFilter From(string? q, string? state, string? source, string? page)
    {
        var text = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        if (text is { Length: > MaxQuery })
            text = text[..MaxQuery];
        return new PlayerListFilter(
            text,
            States.Contains(state ?? "") ? state : null,
            Sources.Contains(source ?? "") ? source : null,
            int.TryParse(page, NumberStyles.None, CultureInfo.InvariantCulture, out var p) && p is >= 1 and <= 100_000 ? p : 1
        );
    }

    /// <summary>The query-string pairs that keep this filter, for links and the other list's form.</summary>
    public IEnumerable<(string Key, string Value)> Pairs(bool withPage = false)
    {
        if (Q is not null)
            yield return ("pq", Q);
        if (State is not null)
            yield return ("ps", State);
        if (Source is not null)
            yield return ("psrc", Source);
        if (withPage && Page > 1)
            yield return ("pp", Page.ToString(CultureInfo.InvariantCulture));
    }
}

/// <summary>The proxy list's filters (<c>xq</c>, <c>xs</c>, <c>xt</c>), applied in memory: the list holds at most a thousand.</summary>
public sealed record ProxyListFilter(string? Q, string? State, string? Type)
{
    public const int MaxQuery = 64;
    public static readonly IReadOnlyList<string> States = ["working", "failed", "unchecked"];

    public static readonly ProxyListFilter None = new(null, null, null);

    public bool Any => Q is not null || State is not null || Type is not null;

    public static ProxyListFilter From(string? q, string? state, string? type)
    {
        var text = string.IsNullOrWhiteSpace(q) ? null : q.Trim();
        if (text is { Length: > MaxQuery })
            text = text[..MaxQuery];
        return new ProxyListFilter(
            text,
            States.Contains(state ?? "") ? state : null,
            RedeemProxy.Schemes.Contains(type ?? "") ? type : null
        );
    }

    public IReadOnlyList<GiftProxyEntry> Apply(IReadOnlyList<GiftProxyEntry> entries) =>
        entries
            .Where(e => Q is null || e.Proxy.Label.Contains(Q, StringComparison.OrdinalIgnoreCase))
            .Where(e => Type is null || e.Proxy.Scheme == Type)
            .Where(e =>
                State switch
                {
                    "working" => e.Check is { Ok: true },
                    "failed" => e.Check is { Ok: false },
                    "unchecked" => e.Check is null,
                    _ => true,
                }
            )
            .ToList();

    public IEnumerable<(string Key, string Value)> Pairs()
    {
        if (Q is not null)
            yield return ("xq", Q);
        if (State is not null)
            yield return ("xs", State);
        if (Type is not null)
            yield return ("xt", Type);
    }
}
