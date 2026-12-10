using Kingshot_Utils.Features.GiftCodes;
using Kingshot_Utils.Features.ShareChat;

namespace Kingshot_Utils.Tests.ShareChat;

/// <summary>A shared code must still be usable: active and not past its expiry, even if the background check lags.</summary>
public sealed class ChatCodesTests
{
    private static readonly DateTime Now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private static GiftCode Code(GiftCodeStatus status, DateTime? expires) =>
        new(1, "ALPHA1", status, expires, Now.AddDays(-3), Now.AddDays(-3), null, "test", null);

    [Fact]
    public void Active_code_without_expiry_is_live() => Assert.True(ChatCodes.IsLive(Code(GiftCodeStatus.Active, null), Now));

    [Fact]
    public void Active_code_before_expiry_is_live() => Assert.True(ChatCodes.IsLive(Code(GiftCodeStatus.Active, Now.AddHours(1)), Now));

    [Fact]
    public void Active_code_past_expiry_is_not_live() => Assert.False(ChatCodes.IsLive(Code(GiftCodeStatus.Active, Now.AddMinutes(-1)), Now));

    [Fact]
    public void Pending_code_is_not_live() => Assert.False(ChatCodes.IsLive(Code(GiftCodeStatus.Pending, null), Now));
}
