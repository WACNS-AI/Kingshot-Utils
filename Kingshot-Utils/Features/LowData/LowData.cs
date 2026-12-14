using Kingshot_Utils.Settings;
using Microsoft.Net.Http.Headers;

namespace Kingshot_Utils.Features.LowData;

/// <summary>How this request was resolved: the mode that applies, and whether it came from the Save-Data header (so a device that sends it is told to Vary).</summary>
public sealed record LowDataState(bool On, bool FromHeader, bool DeviceAsking);

/// <summary>Low-data mode for the current request. Resolved once per request; every cut is an admin switch (<see cref="LowDataSettings"/>).</summary>
public interface ILowData
{
    LowDataState State(HttpContext context);

    bool IsOn(HttpContext context);
    bool CutImages(HttpContext context);
    bool CutFonts(HttpContext context);
    bool CutMotion(HttpContext context);

    /// <summary>1 when low-data is off; otherwise the admin's multiplier for polling intervals.</summary>
    int PollMultiplier(HttpContext context);

    bool PauseHiddenPolling(HttpContext context);
}

public sealed class LowData(ISettings settings) : ILowData
{
    private const string ItemKey = "k.lowdata";

    public LowDataState State(HttpContext context)
    {
        if (context.Items[ItemKey] is LowDataState cached)
            return cached;

        var state = Resolve(context);
        context.Items[ItemKey] = state;
        return state;
    }

    // Order: the switch, the visitor's own choice (cookie), the admin's default mode, then the device's Save-Data signal.
    private LowDataState Resolve(HttpContext context)
    {
        var asking = SaveDataRequested(context.Request);
        if (!settings.Current(LowDataSettings.Enabled))
            return new LowDataState(false, false, asking);

        if (LowDataCookie.Read(context.Request) is { } chosen)
            return new LowDataState(chosen == LowDataMode.On, false, asking);

        var fallback = settings.Current(LowDataSettings.DefaultMode);
        if (fallback == "on")
            return new LowDataState(true, false, asking);
        if (fallback == "off")
            return new LowDataState(false, false, asking);

        // The page now depends on a request header: caches must keep one copy per value of it.
        if (!context.Response.HasStarted)
            context.Response.Headers.Append(HeaderNames.Vary, "Save-Data");
        return new LowDataState(asking, true, asking);
    }

    private static bool SaveDataRequested(HttpRequest request) =>
        string.Equals(request.Headers["Save-Data"].ToString().Trim(), "on", StringComparison.OrdinalIgnoreCase);

    public bool IsOn(HttpContext context) => State(context).On;

    public bool CutImages(HttpContext context) => IsOn(context) && settings.Current(LowDataSettings.CutImages);

    public bool CutFonts(HttpContext context) => IsOn(context) && settings.Current(LowDataSettings.CutFonts);

    public bool CutMotion(HttpContext context) => IsOn(context) && settings.Current(LowDataSettings.CutMotion);

    public int PollMultiplier(HttpContext context) => IsOn(context) ? Math.Clamp(settings.Current(LowDataSettings.PollMultiplier), 1, 10) : 1;

    public bool PauseHiddenPolling(HttpContext context) => IsOn(context) && settings.Current(LowDataSettings.PauseHiddenPolling);
}
