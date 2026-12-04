using AspNet.Security.OAuth.Discord;
using Microsoft.AspNetCore.Authentication.Facebook;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.OAuth;
using Microsoft.Extensions.Options;

namespace Kingshot_Utils.Features.Accounts;

/// <summary>
/// Fills each provider handler's client ID and secret from <see cref="AuthProviderStore"/> and drops the handler's cached options
/// whenever the store changes, so a saved credential applies on the next request without a restart.
/// </summary>
public sealed class ProviderOptionsSetup
    : IPostConfigureOptions<GoogleOptions>,
        IPostConfigureOptions<DiscordAuthenticationOptions>,
        IPostConfigureOptions<FacebookOptions>
{
    /// <summary>Stands in until real credentials are saved so options validation passes; disabled providers are refused elsewhere.</summary>
    public const string Placeholder = "not-configured";

    private readonly AuthProviderStore _store;

    public ProviderOptionsSetup(
        AuthProviderStore store,
        IOptionsMonitorCache<GoogleOptions> google,
        IOptionsMonitorCache<DiscordAuthenticationOptions> discord,
        IOptionsMonitorCache<FacebookOptions> facebook
    )
    {
        _store = store;
        store.Changed += provider =>
        {
            switch (provider)
            {
                case AuthProviders.Google:
                    google.TryRemove(AuthProviders.Google);
                    break;
                case AuthProviders.Discord:
                    discord.TryRemove(AuthProviders.Discord);
                    break;
                case AuthProviders.Facebook:
                    facebook.TryRemove(AuthProviders.Facebook);
                    break;
            }
        };
    }

    public void PostConfigure(string? name, GoogleOptions options) => Fill(name, AuthProviders.Google, options);

    public void PostConfigure(string? name, DiscordAuthenticationOptions options) => Fill(name, AuthProviders.Discord, options);

    public void PostConfigure(string? name, FacebookOptions options) => Fill(name, AuthProviders.Facebook, options);

    private void Fill(string? name, string provider, OAuthOptions options)
    {
        if (name != provider)
            return;
        var creds = _store.GetCredentials(provider);
        options.ClientId = creds?.ClientId ?? Placeholder;
        options.ClientSecret = creds?.Secret ?? Placeholder;
    }
}
