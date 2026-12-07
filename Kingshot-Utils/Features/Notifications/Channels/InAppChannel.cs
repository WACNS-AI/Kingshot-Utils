namespace Kingshot_Utils.Features.Notifications.Channels;

/// <summary>
/// The inbox. A delivery row is the inbox entry itself, so there is nothing to send: the delivery job marks it sent when it is due.
/// It ignores quiet hours and daily caps, and always receives (unless the owner switches the channel off).
/// </summary>
public sealed class InAppChannel : INotificationChannel
{
    public string Key => ChannelKeys.InApp;

    public ChannelKind Kind => ChannelKind.User;

    public ChannelLimits Limits { get; } = new(0, 0);

    public bool IsAvailable(NotifyChannelSettings s) => s.IsOn(Key);

    public Task<SendResult> SendAsync(RenderedMessage m, ChannelRecipient r, CancellationToken ct) => Task.FromResult(SendResult.Sent);
}
