using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Kingshot_Utils.Features.Accounts;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.ShareChat;

/// <summary>What the "Copy for chat" partials show: the sheet's id, the formats the settings offer (in their order), the open-link limit and whether the reader is signed in.</summary>
public sealed record ChatShareVm(
    string SheetId,
    bool Enabled,
    IReadOnlyList<string> Formats,
    int MaxUrlLength,
    bool SignedIn,
    string Kind,
    string Key
);

public static class ChatShareView
{
    /// <summary>The view model of one button. Reads the in-memory settings copy only: never waits on the database.</summary>
    public static ChatShareVm For(ChatShareRef reference, ISettings settings, ClaimsPrincipal user)
    {
        var formats = settings
            .Current(ChatShareSettings.Formats)
            .Select(token => ChatFormats.TryParse(token, out var format) ? ChatFormats.Token(format) : null)
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new ChatShareVm(
            SheetId: SheetIdFor(reference),
            Enabled: settings.Current(ChatShareSettings.Enabled),
            Formats: formats,
            MaxUrlLength: settings.Current(ChatShareSettings.MaxUrlLength),
            SignedIn: new CurrentVisitor(user).UserId is not null,
            Kind: reference.Kind,
            Key: reference.Key
        );
    }

    /// <summary>A short, markup-safe id for the sheet: the kind and key can hold characters an id cannot.</summary>
    private static string SheetIdFor(ChatShareRef reference)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(reference.Kind + "\n" + reference.Key));
        return "chat-" + Convert.ToHexString(hash, 0, 6).ToLowerInvariant();
    }
}
