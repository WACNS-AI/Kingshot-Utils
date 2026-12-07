using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Features.AdminSite;

/// <summary>The count in the admin header pill: Bad and Warn items the reader may open. Never throws: a broken queue must not break every admin page.</summary>
public static class NeedsYouBadge
{
    public static async Task<int> CountAsync(INeedsYouService queue, ISettings settings, bool isOwner, ILogger? logger, CancellationToken ct)
    {
        try
        {
            if (!settings.Current(AdminQueueSettings.Enabled) || !settings.Current(AdminQueueSettings.HeaderBadge))
                return 0;
            return (await queue.GetAsync(ct)).For(isOwner).Attention;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "The admin header could not read the Needs you queue");
            return 0;
        }
    }
}
