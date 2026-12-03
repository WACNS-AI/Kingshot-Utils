namespace Kingshot_Utils.Admin;

/// <summary>
/// Lets one database backup run at a time. The gate is held until the download has been sent, not just until the dump is
/// written, so a second owner is refused while the first file is still on its way out. A request that finds it taken is
/// refused at once, not queued.
/// </summary>
public sealed class BackupGate
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>Where the dump file is written while it is built and sent. Tests point it at their own folder.</summary>
    public string TempDirectory { get; set; } = Path.GetTempPath();

    public bool TryEnter() => _gate.Wait(0);

    /// <summary>Call only after a successful <see cref="TryEnter"/>, and exactly once.</summary>
    public void Exit() => _gate.Release();
}
