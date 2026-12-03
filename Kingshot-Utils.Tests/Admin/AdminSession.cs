using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Kingshot_Utils.Tests.Admin;

/// <summary>
/// A cookie-carrying test client for the owner area. WebApplicationFactory clients keep no cookies,
/// so this holds them by hand and fetches real antiforgery tokens the way a browser would.
/// Task 9 tests: <c>var owner = await AdminSession.SignedInAsync(factory);</c>
/// </summary>
public sealed class AdminSession
{
    public const string OwnerPassword = "owner-pass";

    private static readonly Regex TokenPattern = new("name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"");
    private readonly Dictionary<string, string> _cookies = new();

    public AdminSession(WebApplicationFactory<Program> factory)
    {
        Client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, BaseAddress = factory.ClientOptions.BaseAddress });
    }

    public HttpClient Client { get; }

    /// <summary>Sends <paramref name="name"/>=<paramref name="value"/> with every later request (a culture cookie, say).</summary>
    public void SetCookie(string name, string value) => _cookies[name] = value;

    public async Task<HttpResponseMessage> GetAsync(string url)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendAsync(req);
    }

    /// <summary>Loads <paramref name="formUrl"/>, then posts to <paramref name="postUrl"/> with a real antiforgery token merged into <paramref name="fields"/>.</summary>
    public async Task<HttpResponseMessage> PostFormAsync(string formUrl, string postUrl, Dictionary<string, string> fields)
    {
        var page = await GetAsync(formUrl);
        var html = await page.Content.ReadAsStringAsync();
        var token = TokenPattern.Match(html).Groups[1].Value;
        Assert.NotEmpty(token);

        var body = new Dictionary<string, string>(fields) { ["__RequestVerificationToken"] = token };
        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl) { Content = new FormUrlEncodedContent(body) };
        return await SendAsync(req);
    }

    /// <summary>Like <see cref="PostFormAsync"/>, with a field that may repeat (a checkbox and its hidden twin).</summary>
    public async Task<HttpResponseMessage> PostFormPairsAsync(string formUrl, string postUrl, IEnumerable<KeyValuePair<string, string>> fields)
    {
        var html = await (await GetAsync(formUrl)).Content.ReadAsStringAsync();
        var token = TokenPattern.Match(html).Groups[1].Value;
        Assert.NotEmpty(token);
        var body = fields.Append(new("__RequestVerificationToken", token));
        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl) { Content = new FormUrlEncodedContent(body) };
        return await SendAsync(req);
    }

    /// <summary>Posts <paramref name="fields"/> as they are: no antiforgery token, as a forged cross-site request would.</summary>
    public async Task<HttpResponseMessage> PostWithoutTokenAsync(string postUrl, Dictionary<string, string>? fields = null)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl) { Content = new FormUrlEncodedContent(fields ?? []) };
        return await SendAsync(req);
    }

    /// <summary>Like <see cref="PostFormAsync"/>, as multipart form data with one file.</summary>
    public async Task<HttpResponseMessage> PostFileAsync(
        string formUrl,
        string postUrl,
        Dictionary<string, string> fields,
        string fileField,
        byte[] file,
        string fileName
    )
    {
        var html = await (await GetAsync(formUrl)).Content.ReadAsStringAsync();
        var token = TokenPattern.Match(html).Groups[1].Value;
        Assert.NotEmpty(token);

        using var body = new MultipartFormDataContent();
        foreach (var (k, v) in fields.Append(new("__RequestVerificationToken", token)))
            body.Add(new StringContent(v), k);
        body.Add(new ByteArrayContent(file), fileField, fileName);
        using var req = new HttpRequestMessage(HttpMethod.Post, postUrl) { Content = body };
        return await SendAsync(req);
    }

    public Task<HttpResponseMessage> LoginAsync(string password) =>
        PostFormAsync("/admin/login", "/admin/login", new() { ["password"] = password });

    /// <summary>Signs in as the owner with the factory's initial password and returns the session.</summary>
    public static async Task<AdminSession> SignedInAsync(WebApplicationFactory<Program> factory)
    {
        var session = new AdminSession(factory);
        var res = await session.LoginAsync(OwnerPassword);
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        return session;
    }

    /// <summary>A GET with control over when it completes (headers only) and over cancellation.</summary>
    public async Task<HttpResponseMessage> GetAsync(string url, HttpCompletionOption completion, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        return await SendAsync(req, completion, ct);
    }

    private async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage req,
        HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead,
        CancellationToken ct = default
    )
    {
        if (_cookies.Count > 0)
        {
            req.Headers.Add("Cookie", string.Join("; ", _cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var res = await Client.SendAsync(req, completion, ct);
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
