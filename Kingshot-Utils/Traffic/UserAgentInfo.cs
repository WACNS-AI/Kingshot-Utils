using System.Text.RegularExpressions;

namespace Kingshot_Utils.Traffic;

/// <summary>
/// What a user-agent string says about the client: device class, operating system, browser and whether it is a bot.
/// A small built-in parser: good enough for traffic summaries, not a fingerprint. Order matters in every list
/// (Edge and Opera also say "Chrome"; Chrome also says "Safari"; iPadOS can claim to be a Mac).
/// </summary>
public sealed partial record UserAgentInfo(string Device, string? Os, string? Browser, bool IsBot)
{
    public const string Desktop = "desktop";
    public const string Mobile = "mobile";
    public const string Tablet = "tablet";
    public const string Bot = "bot";
    public const string Unknown = "unknown";

    [GeneratedRegex(
        @"bot\b|bot/|crawl|spider|slurp|mediapartners|facebookexternalhit|facebookcatalog|embedly|preview|whatsapp|telegrambot|discordbot|slackbot|twitterbot|linkedinbot|pinterest|bingpreview|headlesschrome|lighthouse|pingdom|uptime|monitor|curl/|wget/|python-requests|python-urllib|aiohttp|httpx|go-http-client|okhttp|java/|libwww|scrapy|axios/|node-fetch|postman|insomnia|httpclient|feedfetcher|ahrefs|semrush|mj12|dotbot|petalbot|yandex|baiduspider|duckduckbot|applebot|gptbot|claudebot|ccbot|bytespider|amazonbot",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant
    )]
    private static partial Regex BotPattern();

    private static readonly (string Needle, string Name)[] Browsers =
    [
        ("Edg/", "Edge"),
        ("EdgA/", "Edge"),
        ("EdgiOS/", "Edge"),
        ("OPR/", "Opera"),
        ("OPiOS/", "Opera"),
        ("SamsungBrowser/", "Samsung Internet"),
        ("YaBrowser/", "Yandex"),
        ("UCBrowser/", "UC Browser"),
        ("Vivaldi/", "Vivaldi"),
        ("FxiOS/", "Firefox"),
        ("Firefox/", "Firefox"),
        ("CriOS/", "Chrome"),
        ("Chrome/", "Chrome"),
        ("Chromium/", "Chromium"),
        ("Safari/", "Safari"),
        ("MSIE ", "Internet Explorer"),
        ("Trident/", "Internet Explorer"),
    ];

    private static readonly (string Needle, string Name)[] Systems =
    [
        ("Windows NT", "Windows"),
        ("Android", "Android"),
        ("iPhone", "iOS"),
        ("iPad", "iPadOS"),
        ("iPod", "iOS"),
        ("CrOS", "ChromeOS"),
        ("Mac OS X", "macOS"),
        ("Macintosh", "macOS"),
        ("Linux", "Linux"),
    ];

    public static UserAgentInfo Parse(string? ua)
    {
        if (string.IsNullOrWhiteSpace(ua))
            return new UserAgentInfo(Unknown, null, null, true);

        var isBot = BotPattern().IsMatch(ua);
        var os = Systems.FirstOrDefault(s => ua.Contains(s.Needle, StringComparison.Ordinal)).Name;
        var browser = Browsers.FirstOrDefault(b => ua.Contains(b.Needle, StringComparison.Ordinal)).Name;

        string device;
        if (isBot)
            device = Bot;
        else if (
            ua.Contains("iPad", StringComparison.Ordinal)
            || ua.Contains("Tablet", StringComparison.OrdinalIgnoreCase)
            || (ua.Contains("Android", StringComparison.Ordinal) && !ua.Contains("Mobile", StringComparison.Ordinal))
        )
            device = Tablet;
        else if (
            ua.Contains("Mobi", StringComparison.Ordinal)
            || ua.Contains("iPhone", StringComparison.Ordinal)
            || ua.Contains("iPod", StringComparison.Ordinal)
        )
            device = Mobile;
        else if (os is not null)
            device = Desktop;
        else
            device = Unknown;

        return new UserAgentInfo(device, os, browser, isBot);
    }
}
