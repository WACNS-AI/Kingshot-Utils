using System.Runtime.ExceptionServices;

namespace Kingshot_Utils.Data;

/// <summary>
/// Remembers a failed database read for a short lifetime, so a database that is down is not asked again by every request
/// in that window. The window counts from when the failure was recorded (call <see cref="Remember"/> from the catch block,
/// after the read has failed), not from when the read started: a database that hangs before it fails must not leave an
/// already-expired memory. Thread-safe: one volatile reference to an immutable record, no locks.
/// </summary>
public sealed class FailureMemory(TimeProvider time, TimeSpan lifetime)
{
    private volatile Failure? _last;

    private sealed record Failure(ExceptionDispatchInfo Error, DateTimeOffset RememberedAt);

    /// <summary>True while a failure remembered less than the lifetime ago is held.</summary>
    public bool IsRecent => _last is { } last && time.GetUtcNow() < last.RememberedAt + lifetime;

    /// <summary>Rethrows the remembered failure (same exception type and message) while it is recent; otherwise does nothing.</summary>
    public void ThrowIfRecent()
    {
        if (_last is { } last && time.GetUtcNow() < last.RememberedAt + lifetime)
            last.Error.Throw();
    }

    /// <summary>Remembers <paramref name="ex"/> as of now.</summary>
    public void Remember(Exception ex) => _last = new(ExceptionDispatchInfo.Capture(ex), time.GetUtcNow());

    /// <summary>Forgets any remembered failure (after a successful read or write).</summary>
    public void Clear() => _last = null;
}
