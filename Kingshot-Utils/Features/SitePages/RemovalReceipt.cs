using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.DomainEvents;

namespace Kingshot_Utils.Features.SitePages;

/// <summary>
/// What a requester keeps after asking to be removed. <see cref="Token"/> is the private key to the request's status: 32 random
/// bytes, base64url, handed out once. Only its SHA-256 is stored, so nothing in the database or a log can reopen the request.
/// The token never prints: <c>ToString()</c>, logging and exception messages show <c>***</c>.
/// </summary>
public sealed record RemovalReceipt(long RequestId, string Token)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("RequestId = ").Append(RequestId).Append(", Token = ").Append(Hidden);
        return true;
    }

    private const string Hidden = "***";
}

/// <summary>Where a removal request or removal came from.</summary>
public static class RemovalSources
{
    /// <summary>The public form (a request), or the owner accepting one (a removal).</summary>
    public const string Form = "form", Owner = "owner";

    /// <summary>Accepted at once because the requester is the verified holder.</summary>
    public const string Self = "self";
}

public static class ReceiptTokens
{
    public const int Bytes = 32;

    /// <summary>A new random token and the hash to store for it.</summary>
    public static (string Token, string Hash) Create()
    {
        var token = Base64Url(RandomNumberGenerator.GetBytes(Bytes));
        return (token, Hash(token));
    }

    /// <summary>True for a string shaped like a token this class makes (43 base64url characters); anything else cannot be a receipt and is not looked up.</summary>
    public static bool LooksLikeToken(string? token) =>
        token is { Length: 43 } && token.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_');

    /// <summary>Lower-case hex SHA-256 of the token's UTF-8 bytes (64 characters).</summary>
    public static string Hash(string token) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>A player was put on the removal list and their stored copies deleted (<paramref name="Source"/> is owner or self). Never carries a receipt token.</summary>
public sealed record PlayerOptedOut(string GovernorId, string? Uid, string Source, DateTime OccurredUtc) : IDomainEvent;

/// <summary>A player was taken off the removal list. Copies deleted when they opted out are not restored.</summary>
public sealed record PlayerOptOutReverted(string GovernorId, DateTime OccurredUtc) : IDomainEvent;
