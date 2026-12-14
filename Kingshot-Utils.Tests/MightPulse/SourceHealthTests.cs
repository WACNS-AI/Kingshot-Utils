using Kingshot_Utils.MightPulse;
using Kingshot_Utils.MightPulse.Keys;
using Kingshot_Utils.Settings;

namespace Kingshot_Utils.Tests.MightPulse;

public class SourceHealthTests
{
    private static ApiKeyHealth Key(bool breakerOpen) => new(1, "k", "1234", true, false, breakerOpen, null, null);

    [Fact]
    public void Cached_only_mode_is_paused() =>
        Assert.Equal(SavedCopyPolicy.Paused, SourceHealth.FallbackReason(new SiteSettings { CachedOnlyMode = true }, [Key(false)], true));

    [Fact]
    public void The_api_switched_off_is_paused() =>
        Assert.Equal(SavedCopyPolicy.Paused, SourceHealth.FallbackReason(new SiteSettings { MightPulseApiEnabled = false }, [Key(false)], true));

    [Fact]
    public void Every_breaker_open_is_busy() =>
        Assert.Equal(SavedCopyPolicy.Busy, SourceHealth.FallbackReason(new SiteSettings(), [Key(true), Key(true)], false));

    [Fact]
    public void No_keys_is_limit() =>
        Assert.Equal(SavedCopyPolicy.Limit, SourceHealth.FallbackReason(new SiteSettings(), [], false));

    [Fact]
    public void No_room_with_a_closed_breaker_is_limit() =>
        Assert.Equal(SavedCopyPolicy.Limit, SourceHealth.FallbackReason(new SiteSettings(), [Key(true), Key(false)], false));

    [Fact]
    public void An_available_key_is_live() =>
        Assert.Null(SourceHealth.FallbackReason(new SiteSettings(), [Key(false)], true));
}
