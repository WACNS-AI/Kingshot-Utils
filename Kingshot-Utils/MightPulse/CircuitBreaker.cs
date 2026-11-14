namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Opens after consecutive failures, stays open for the cool-down, then half-opens and lets
/// exactly one trial call through: success closes it, failure re-opens it. Thread-safe singleton.
/// </summary>
public sealed class CircuitBreaker(TimeProvider time, int failureThreshold = 5, TimeSpan? coolDown = null)
{
    private enum State
    {
        Closed,
        Open,
        HalfOpen,
    }

    private readonly TimeSpan _coolDown = coolDown ?? TimeSpan.FromMinutes(2);
    private readonly object _gate = new();
    private State _state = State.Closed;
    private int _failures;
    private DateTimeOffset _until;

    /// <summary>
    /// Side-effect-free peek. True while Open (cool-down not elapsed) and while HalfOpen with a
    /// trial already granted (and not yet expired). False when Closed, or when the cool-down has
    /// elapsed and a trial is available. Reading it never consumes the trial.
    /// </summary>
    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                return _state != State.Closed && time.GetUtcNow() < _until;
            }
        }
    }

    /// <summary>
    /// Call once per outgoing call, then report RecordSuccess/RecordFailure. True when the call may
    /// proceed: Closed, or the single half-open trial (claimed after the cool-down). A granted
    /// trial that is never reported is re-granted after another cool-down.
    /// </summary>
    public bool TryAcquire()
    {
        lock (_gate)
        {
            if (_state == State.Closed)
                return true;
            var now = time.GetUtcNow();
            if (now < _until)
                return false;
            _state = State.HalfOpen;
            _until = now + _coolDown;
            return true;
        }
    }

    /// <summary>
    /// Releases a granted half-open trial that ended without a verdict (e.g. the caller cancelled):
    /// the next TryAcquire grants it again immediately. No-op when Closed or Open; counts neither
    /// success nor failure.
    /// </summary>
    public void AbortTrial()
    {
        lock (_gate)
        {
            if (_state == State.HalfOpen)
                _until = time.GetUtcNow();
        }
    }

    public void RecordSuccess()
    {
        lock (_gate)
        {
            _failures = 0;
            _state = State.Closed;
        }
    }

    public void RecordFailure()
    {
        lock (_gate)
        {
            if (_state == State.HalfOpen || ++_failures >= failureThreshold)
            {
                _state = State.Open;
                _until = time.GetUtcNow() + _coolDown;
            }
        }
    }
}
