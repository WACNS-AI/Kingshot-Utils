namespace Kingshot_Utils.Admin;

/// <summary>
/// Lets one database backup run at a time. A request that finds it taken is refused at once, not queued: a second export
/// would hold a second copy of the whole database in the server's temp folder.
/// </summary>
public sealed class BackupGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public bool TryEnter() => _gate.Wait(0);

    /// <summary>Call only after a successful <see cref="TryEnter"/>.</summary>
    public void Exit() => _gate.Release();
}
