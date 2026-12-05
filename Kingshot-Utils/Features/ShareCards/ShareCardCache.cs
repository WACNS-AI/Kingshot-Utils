using System.Security.Cryptography;
using System.Text;

namespace Kingshot_Utils.Features.ShareCards;

/// <summary>
/// Rendered cards on disk. A file is named from a hash of (kind, id) and a hash of the drawn fields, so odd characters in
/// an id never reach the file system and a changed field is a new file. Entries older than the max age count as missing;
/// after a write the oldest files go until the folder is within the cap. Disk trouble never fails a request.
/// </summary>
public sealed class ShareCardCache(string directory, TimeProvider time, ILogger<ShareCardCache>? logger = null)
{
    private readonly object _gate = new();

    public static string Key(ShareCardFields fields)
    {
        var kind = fields.Kind;
        var entity = Hex(SHA256.HashData(Encoding.UTF8.GetBytes(kind + "\n" + fields.EntityId)), 8);
        var drawn = Hex(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\u001f", fields.Kind, fields.Title, fields.Tag, fields.Kid, fields.HeadlineLabel, fields.HeadlineValue, fields.SiteName))), 16);
        return $"{kind}-{entity}-{drawn}";
    }

    private static string Hex(byte[] bytes, int take) => Convert.ToHexString(bytes, 0, take).ToLowerInvariant();

    private string PathOf(string key) => Path.Combine(directory, key + ".png");

    public byte[]? TryGet(string key, TimeSpan maxAge)
    {
        try
        {
            var path = PathOf(key);
            if (!File.Exists(path))
                return null;
            if (time.GetUtcNow().UtcDateTime - File.GetLastWriteTimeUtc(path) > maxAge)
                return null;
            return File.ReadAllBytes(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogWarning(ex, "Share-card cache read failed");
            return null;
        }
    }

    public void Put(string key, byte[] png, long maxBytes)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(directory);
                var temp = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
                File.WriteAllBytes(temp, png);
                File.Move(temp, PathOf(key), overwrite: true);
                File.SetLastWriteTimeUtc(PathOf(key), time.GetUtcNow().UtcDateTime);
                Evict(maxBytes);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger?.LogWarning(ex, "Share-card cache write failed");
        }
    }

    private void Evict(long maxBytes)
    {
        var dir = new DirectoryInfo(directory);
        // A write that died half way leaves a .tmp behind; nothing reads those, so they only go.
        foreach (var stale in dir.GetFiles("*.tmp").Where(f => time.GetUtcNow().UtcDateTime - f.LastWriteTimeUtc > TimeSpan.FromHours(1)))
        {
            try
            {
                stale.Delete();
            }
            catch (IOException) { }
        }

        var files = dir.GetFiles("*.png").OrderBy(f => f.LastWriteTimeUtc).ThenBy(f => f.Name, StringComparer.Ordinal).ToList();
        var total = files.Sum(f => f.Length);
        foreach (var f in files)
        {
            if (total <= maxBytes)
                break;
            var size = f.Length;
            try
            {
                f.Delete();
                total -= size;
            }
            catch (IOException) { }
        }
    }
}
