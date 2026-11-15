using System.Text.Json;
using System.Text.Json.Serialization;
using Kingshot_Utils.Secrets;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Security;

/// <summary>What a page needs to render reCAPTCHA: the site key and the kind of key it is.</summary>
public sealed record RecaptchaWidget(string SiteKey, RecaptchaKind Kind);

/// <summary>
/// Google reCAPTCHA on public forms (pattern from the owner's remoteapps <c>RecaptchaValidator</c>, rebuilt): switchable
/// in admin, off until the owner adds both keys. The secret is stored encrypted and sent in a POST body, never in a URL.
/// When it is on, anything but a confirmed "success" (and, for v3 answers, a score at or above the owner's minimum)
/// fails, including Google being unreachable.
/// </summary>
public sealed class RecaptchaValidator(
    IHttpClientFactory http,
    ISecretProtector protector,
    ISiteSettingsService settings,
    ILogger<RecaptchaValidator>? logger = null
)
{
    public const string ClientName = "recaptcha";
    public const string VerifyUrl = "https://www.google.com/recaptcha/api/siteverify";
    public const string FormField = "g-recaptcha-response";

    /// <summary>v3 action names, one per form, so a token made for one form is refused on another.</summary>
    public const string ActionRegister = "register";
    public const string ActionSignup = "signup";

    /// <summary>The site key to render the widget with, or null when reCAPTCHA is off or not fully set up.</summary>
    public async Task<string?> SiteKeyAsync(CancellationToken ct = default) => (await WidgetAsync(ct))?.SiteKey;

    /// <summary>The site key and its kind (v2 checkbox or v3 score), or null when reCAPTCHA is off or not fully set up.</summary>
    public async Task<RecaptchaWidget?> WidgetAsync(CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        return s.RecaptchaEnabled && !string.IsNullOrWhiteSpace(s.RecaptchaSiteKey) && s.RecaptchaSecretProtected is not null
            ? new RecaptchaWidget(s.RecaptchaSiteKey, s.RecaptchaKind)
            : null;
    }

    /// <summary>
    /// True when reCAPTCHA is off, or Google confirms the token. For a v3 key the answer must also carry a score at or
    /// above the owner's minimum and, when <paramref name="action"/> is given, that action (a token made for another
    /// form is refused).
    /// </summary>
    public async Task<bool> PassesAsync(string? token, string? remoteIp, CancellationToken ct = default) =>
        await PassesAsync(token, remoteIp, null, ct);

    public async Task<bool> PassesAsync(string? token, string? remoteIp, string? action, CancellationToken ct = default)
    {
        var s = await settings.GetAsync(ct);
        if (await WidgetAsync(ct) is not { } widget)
            return true;
        if (string.IsNullOrWhiteSpace(token))
            return false;
        var secret = protector.Unprotect(SecretPurposes.RecaptchaSecret, s.RecaptchaSecretProtected!);
        if (secret is null)
        {
            logger?.LogWarning("The stored reCAPTCHA secret could not be decrypted");
            return false;
        }

        var fields = new Dictionary<string, string> { ["secret"] = secret, ["response"] = token };
        if (!string.IsNullOrEmpty(remoteIp))
            fields["remoteip"] = remoteIp;
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(10));
            using var response = await http.CreateClient(ClientName).PostAsync(VerifyUrl, new FormUrlEncodedContent(fields), cts.Token);
            if (!response.IsSuccessStatusCode)
                return false;
            var answer = await JsonSerializer.DeserializeAsync<Answer>(
                await response.Content.ReadAsStreamAsync(cts.Token),
                cancellationToken: cts.Token
            );
            if (answer is not { Success: true })
                return false;
            if (widget.Kind == RecaptchaKind.Checkbox)
                return answer.Score is null || answer.Score >= s.RecaptchaMinScore;
            // v3: a score is required (a checkbox token carries none), and the action must match when the form names one.
            return answer.Score is { } score
                && score >= s.RecaptchaMinScore
                && (action is null || answer.Action is null || string.Equals(answer.Action, action, StringComparison.Ordinal));
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            logger?.LogInformation(ex, "reCAPTCHA verification could not be completed");
            return false;
        }
    }

    private sealed class Answer
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("score")]
        public double? Score { get; set; }

        [JsonPropertyName("action")]
        public string? Action { get; set; }
    }
}
