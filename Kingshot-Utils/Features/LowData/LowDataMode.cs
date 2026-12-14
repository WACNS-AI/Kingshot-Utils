namespace Kingshot_Utils.Features.LowData;

/// <summary>A visitor's low-data choice on this device: follow the device's Save-Data signal, always on, or always off.</summary>
public enum LowDataMode
{
    Auto,
    On,
    Off,
}

public static class LowDataModes
{
    public static string ToValue(LowDataMode mode) =>
        mode switch
        {
            LowDataMode.On => "on",
            LowDataMode.Off => "off",
            _ => "auto",
        };

    /// <summary>An exact, lower-case "on", "auto" or "off" (what a form or cookie carries); anything else is not a mode.</summary>
    public static bool TryParse(string? value, out LowDataMode mode)
    {
        mode = LowDataMode.Auto;
        switch (value)
        {
            case "on":
                mode = LowDataMode.On;
                return true;
            case "off":
                mode = LowDataMode.Off;
                return true;
            case "auto":
                return true;
            default:
                return false;
        }
    }
}

/// <summary>The one place the <c>k_lowdata</c> cookie is written. HttpOnly: no script needs it, the server draws the page for it.</summary>
public static class LowDataCookie
{
    public const string Name = "k_lowdata";

    public static CookieOptions Options(HttpRequest request) =>
        new()
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            IsEssential = true,
            HttpOnly = true,
            Secure = request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Path = "/",
        };

    /// <summary>The explicit choice the cookie holds: only "on" or "off" count; a missing or garbled cookie means no choice.</summary>
    public static LowDataMode? Read(HttpRequest request) =>
        request.Cookies.TryGetValue(Name, out var raw) && LowDataModes.TryParse(raw, out var mode) && mode != LowDataMode.Auto ? mode : null;

    /// <summary>"auto" removes the cookie, so a device that goes back to Auto leaves nothing behind.</summary>
    public static void Write(HttpResponse response, HttpRequest request, LowDataMode mode)
    {
        if (mode == LowDataMode.Auto)
            response.Cookies.Delete(Name, new CookieOptions { Path = "/", Secure = request.IsHttps, SameSite = SameSiteMode.Lax, HttpOnly = true });
        else
            response.Cookies.Append(Name, LowDataModes.ToValue(mode), Options(request));
    }
}
