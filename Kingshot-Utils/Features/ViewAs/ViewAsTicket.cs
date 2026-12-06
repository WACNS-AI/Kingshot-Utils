using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Kingshot_Utils.Features.ViewAs;

/// <summary>
/// The payload of the view-as cookie. It is only a claim: the cookie is honoured only while the matching
/// <c>view_as_sessions</c> row is open, so the ticket cannot be replayed after Stop.
/// </summary>
public sealed record ViewAsTicket(string Sid, long? Owner, long Target, string Mode, long Started, long Expires)
{
    public const string CookieName = ".KingshotUtils.ViewAs";

    /// <summary>One-request cookie that tells the owner's next page why the view ended.</summary>
    public const string EndedCookieName = ".KingshotUtils.ViewAsEnded";
}

/// <summary>Seals and opens <see cref="ViewAsTicket"/>s with Data Protection (the key ring lives in MySQL, encrypted with the master key).</summary>
public sealed class ViewAsTicketCodec(IDataProtectionProvider provider)
{
    private readonly IDataProtector _protector = provider.CreateProtector("KingshotUtils.ViewAs.Ticket.v1");

    public string Protect(ViewAsTicket ticket) => _protector.Protect(JsonSerializer.Serialize(ticket));

    /// <summary>The ticket, or null for anything that was not sealed by this site (forged, tampered, from an old key ring).</summary>
    public ViewAsTicket? Unprotect(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 2000)
            return null;
        try
        {
            var ticket = JsonSerializer.Deserialize<ViewAsTicket>(_protector.Unprotect(value));
            return ticket is { Sid.Length: 32 } ? ticket : null;
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or JsonException or FormatException)
        {
            return null;
        }
    }
}
