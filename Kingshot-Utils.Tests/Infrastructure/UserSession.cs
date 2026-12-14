using System.Text.RegularExpressions;
using Kingshot_Utils.Features.Accounts;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kingshot_Utils.Tests.Infrastructure;

/// <summary>
/// A cookie-carrying test client for signed-in visitors (the counterpart of AdminSession).
/// <c>var s = await UserSession.SignedInAsync(factory, identity);</c> needs the factory prepared with
/// <see cref="TestSignInStartupFilter.UseTestSignIn"/> before its host is first used.
/// </summary>
public sealed class UserSession
{
    public const string UserCookie = ".KingshotUtils.User";
    public const string ExternalCookie = ".KingshotUtils.External";

    private static readonly Regex TokenPattern = new("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"");
    private readonly Dictionary<string, string> _cookies = new();

    public UserSession(WebApplicationFactory<Program> factory)
    {
        Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = factory.ClientOptions.BaseAddress });
    }

    public HttpClient Client { get; }

    /// <summary>Id of the account behind the site cookie, when signed in through <see cref="SignedInAsync"/>.</summary>
    public long? UserId { get; private set; }

    public bool HasCookie(string name) => _cookies.ContainsKey(name);

    /// <summary>The value the client holds for <paramref name="name"/> (what a browser would send), or null.</summary>
    public string? CookieValue(string name) => _cookies.GetValueOrDefault(name);

    /// <summary>Sends <paramref name="name"/>=<paramref name="value"/> with every later request (a culture cookie, say).</summary>
    public void SetCookie(string name, string value) => _cookies[name] = value;

    public async Task<HttpResponseMessage> GetAsync(string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendAsync(req);
    }

    /// <summary>A GET that says what it accepts (a page request sends <c>text/html</c>, as a browser does).</summary>
    public async Task<HttpResponseMessage> GetAsync(string url, string accept)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Accept.ParseAdd(accept);
        return await SendAsync(req);
    }

    public async Task<HttpResponseMessage> PostAsync(string url, Dictionary<string, string> fields)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
        return await SendAsync(req);
    }

    /// <summary>A form post that says what it accepts (the page script asks for JSON).</summary>
    public async Task<HttpResponseMessage> PostAsync(string url, Dictionary<string, string> fields, string accept)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
        req.Headers.Accept.ParseAdd(accept);
        return await SendAsync(req);
    }

    /// <summary>Posts <paramref name="fields"/> as a browser would: pairs, so a name can repeat (the hours of a sign-up).</summary>
    public async Task<HttpResponseMessage> PostPairsAsync(string url, IEnumerable<KeyValuePair<string, string>> fields)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(fields) };
        return await SendAsync(req);
    }

    /// <summary>Loads <paramref name="formUrl"/> for a real antiforgery token, then posts it with <paramref name="fields"/>.</summary>
    public async Task<HttpResponseMessage> PostFormAsync(string formUrl, string postUrl, Dictionary<string, string>? fields = null)
    {
        var html = await (await GetAsync(formUrl)).Content.ReadAsStringAsync();
        var token = TokenPattern.Match(html).Groups[1].Value;
        Assert.NotEmpty(token);

        var body = new Dictionary<string, string>(fields ?? []) { ["__RequestVerificationToken"] = token };
        return await PostAsync(postUrl, body);
    }

    /// <summary>Like <see cref="PostFormAsync"/>, with a field that may repeat (a checkbox and its hidden twin), in the order given.</summary>
    public async Task<HttpResponseMessage> PostFormPairsAsync(
        string formUrl,
        string postUrl,
        IEnumerable<KeyValuePair<string, string>> fields
    )
    {
        var html = await (await GetAsync(formUrl)).Content.ReadAsStringAsync();
        var token = TokenPattern.Match(html).Groups[1].Value;
        Assert.NotEmpty(token);

        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl)
        {
            Content = new FormUrlEncodedContent(fields.Append(new("__RequestVerificationToken", token))),
        };
        return await SendAsync(req);
    }

    /// <summary>Like <see cref="PostFormPairsAsync"/>, with request headers (what a page script adds, such as <c>X-Requested-With: fetch</c>).</summary>
    public async Task<HttpResponseMessage> PostFormPairsAsync(
        string formUrl,
        string postUrl,
        IEnumerable<KeyValuePair<string, string>> fields,
        IReadOnlyDictionary<string, string> headers
    )
    {
        var html = await (await GetAsync(formUrl)).Content.ReadAsStringAsync();
        var token = TokenPattern.Match(html).Groups[1].Value;
        Assert.NotEmpty(token);

        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl)
        {
            Content = new FormUrlEncodedContent(fields.Append(new("__RequestVerificationToken", token))),
        };
        foreach (var (name, value) in headers)
            req.Headers.Add(name, value);
        return await SendAsync(req);
    }

    /// <summary>Like <see cref="PostFormAsync"/>, as multipart/form-data with one file (an upload form).</summary>
    public async Task<HttpResponseMessage> PostFileAsync(
        string formUrl,
        string postUrl,
        Dictionary<string, string> fields,
        string fileField,
        byte[]? file,
        string fileName = "shot.png"
    )
    {
        var html = await (await GetAsync(formUrl)).Content.ReadAsStringAsync();
        var token = TokenPattern.Match(html).Groups[1].Value;
        Assert.NotEmpty(token);

        var body = new MultipartFormDataContent();
        foreach (var (k, v) in fields.Append(new("__RequestVerificationToken", token)))
            body.Add(new StringContent(v), k);
        if (file is not null)
            body.Add(new ByteArrayContent(file), fileField, fileName);
        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl) { Content = body };
        return await SendAsync(req);
    }

    /// <summary>Plants the external cookie for <paramref name="id"/>; follow with <c>GET /signin/callback</c>.</summary>
    public async Task ExternalAsync(ExternalIdentity id, string? returnUrl = null, long? link = null)
    {
        var res = await PostAsync("/__test/external", Fields(id, returnUrl, link));
        Assert.True(res.IsSuccessStatusCode, $"/__test/external returned {(int)res.StatusCode}; was UseTestSignIn called?");
    }

    public static async Task<UserSession> SignedInAsync(SiteFactory factory, ExternalIdentity id)
    {
        var session = new UserSession(factory);
        var res = await session.PostAsync("/__test/signin", Fields(id, null, null));
        Assert.True(res.IsSuccessStatusCode, $"/__test/signin returned {(int)res.StatusCode}; was UseTestSignIn called?");
        session.UserId = long.Parse(await res.Content.ReadAsStringAsync());
        return session;
    }

    private static Dictionary<string, string> Fields(ExternalIdentity id, string? returnUrl, long? link)
    {
        var f = new Dictionary<string, string>
        {
            ["provider"] = id.Provider,
            ["key"] = id.ProviderKey,
            ["verified"] = id.EmailVerified ? "true" : "false",
        };
        if (id.DisplayName is not null)
            f["name"] = id.DisplayName;
        if (id.Email is not null)
            f["email"] = id.Email;
        if (id.AvatarUrl is not null)
            f["avatar"] = id.AvatarUrl;
        if (returnUrl is not null)
            f["returnUrl"] = returnUrl;
        if (link is not null)
            f["link"] = link.Value.ToString();
        return f;
    }

    private async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req)
    {
        if (_cookies.Count > 0)
        {
            req.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var res = await Client.SendAsync(req);
        if (res.Headers.TryGetValues("Set-Cookie", out var set))
        {
            foreach (var line in set)
            {
                var pair = line.Split(';')[0];
                var eq = pair.IndexOf('=');
                var name = pair[..eq];
                var value = pair[(eq + 1)..];
                if (value.Length == 0 || line.Contains("expires=Thu, 01 Jan 1970", StringComparison.OrdinalIgnoreCase))
                {
                    _cookies.Remove(name);
                }
                else
                {
                    _cookies[name] = value;
                }
            }
        }

        return res;
    }
}
