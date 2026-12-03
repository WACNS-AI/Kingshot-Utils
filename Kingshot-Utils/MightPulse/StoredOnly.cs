namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Marks work on this async flow as "stored data only". A look-up made inside <see cref="Use"/> answers from memory or the stored
/// copy; a miss is <c>Unavailable</c> with error code <see cref="Code"/> and nothing is queued: not the visitor lane, not a
/// refresh-on-view, not an outside call. For pages that must never wait on, or cause, a fetch just by being opened.
/// </summary>
public static class StoredOnly
{
    public const string Code = "stored_only";

    private static readonly AsyncLocal<bool> Current = new();

    public static bool Now => Current.Value;

    /// <summary>Makes every look-up until the returned scope is disposed stored-only; disposing restores the previous value.</summary>
    public static IDisposable Use()
    {
        var previous = Current.Value;
        Current.Value = true;
        return new Scope(previous);
    }

    private sealed class Scope(bool previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }
}
