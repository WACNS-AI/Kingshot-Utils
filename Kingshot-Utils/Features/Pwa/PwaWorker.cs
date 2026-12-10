using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.Pwa;

/// <summary>What the generated service worker is told: its offline page, the files to keep on install and the settings.</summary>
public sealed record PwaWorkerConfig(
    string OfflineUrl,
    IReadOnlyList<string> Precache,
    int NetworkTimeoutMs,
    int MaxStaticEntries
);

/// <summary>
/// Builds <c>/sw.js</c> from <c>sw.template.js</c> (an embedded resource): the page's settings go in as one JSON object and the
/// cache name carries a hash of the template and that object, so a changed worker, setting or icon starts a fresh cache and the
/// old ones are deleted when the new worker activates.
/// </summary>
public static class PwaWorker
{
    /// <summary>
    /// Paths (and what starts with them) the worker never answers from a cache, even if a file under them carried a ?v=. Pages are
    /// never stored at all; this is the second lock for personal, admin and write areas.
    /// </summary>
    public static readonly IReadOnlyList<string> NeverCached =
    [
        "/admin",
        "/account",
        "/notifications",
        "/me",
        "/api",
        "/signin",
        "/signout",
        "/signup",
        "/sw",
    ];

    /// <summary>
    /// Addresses of extra worker scripts, loaded with <c>importScripts</c> at the top of the worker. S6-4 adds the web push handlers
    /// (push, notificationclick, pushsubscriptionchange); the caching rules in the template stay as they are. The browser also checks
    /// these files for changes when it checks the worker.
    /// </summary>
    public static readonly IReadOnlyList<string> ExtensionScripts = ["/js/k/sw-push.js"];

    private static readonly Lazy<string> Template = new(() =>
    {
        var assembly = typeof(PwaWorker).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("sw.template.js", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    });

    public static PwaWorkerConfig ConfigFor(SiteSettings s, IReadOnlyList<string> precache) =>
        new(PwaPaths.Offline, precache, s.PwaNetworkTimeoutMs, s.PwaMaxStaticEntries);

    public static string Render(PwaWorkerConfig config)
    {
        var fields = new Dictionary<string, object?>
        {
            ["offlineUrl"] = config.OfflineUrl,
            ["precache"] = config.Precache,
            ["networkTimeoutMs"] = config.NetworkTimeoutMs,
            ["maxStaticEntries"] = config.MaxStaticEntries,
            ["never"] = NeverCached,
        };
        var withoutVersion = JsonSerializer.Serialize(fields);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Template.Value + withoutVersion)))[..12];
        // The version goes first so the object stays easy to read in a browser's worker view.
        var all = new Dictionary<string, object?> { ["cacheVersion"] = hash };
        foreach (var kv in fields)
            all[kv.Key] = kv.Value;
        var extensions = ExtensionScripts.Count == 0
            ? ""
            : "importScripts(" + string.Join(", ", ExtensionScripts.Select(s => JsonSerializer.Serialize(s))) + ");";
        return Template
            .Value.Replace("/*CONFIG*/ {};", JsonSerializer.Serialize(all) + ";", StringComparison.Ordinal)
            .Replace("/*EXTENSIONS*/", extensions, StringComparison.Ordinal);
    }

    /// <summary>The worker served while the PWA switch is off: it deletes its caches, removes its registration and reloads the open pages.</summary>
    public const string SelfRemoving = """
        /* Kingdom Command service worker: switched off by the site owner. It removes itself. */
        self.addEventListener('install', () => self.skipWaiting());
        self.addEventListener('activate', event => {
          event.waitUntil(
            caches.keys()
              .then(names => Promise.all(names.map(n => caches.delete(n))))
              .then(() => self.registration.unregister())
              .then(() => self.clients.matchAll({ type: 'window' }))
              .then(clients => clients.forEach(c => c.navigate(c.url)))
          );
        });
        """;
}

/// <summary>The addresses the install feature owns.</summary>
public static class PwaPaths
{
    public const string Offline = "/offline";
    public const string Worker = "/sw.js";
    public const string Manifest = "/site.webmanifest";
}
