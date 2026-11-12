namespace Kingshot_Utils.MightPulse;

/// <summary>
/// Opens after consecutive failures, stays open for the cool-down, then half-opens and lets
/// exactly one trial call through: success closes it, failure re-opens it. Thread-safe singleton.
/// </summary>
public sealed class CircuitBreaker(TimeProvider time, int failureThreshold = 5, TimeSpan? coolDown = null)
{
    private enum State { Closed, Open, HalfOpen }

    private readonly TimeSpan _coolDown = coolDown ?? TimeSpan.FromMinutes(2);
    private readonly object _gate = new();
    private State _state = State.Closed;
    private int _failures;
    private DateTimeOffset _until;

    /// <summary>
    /// True when calls must be refused. When the cool-down has elapsed this returns false once
    /// (claiming the single half-open trial); further calls return true until the trial reports
    /// its result. An unreported trial is abandoned after another cool-down.
    /// </summary>
    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                switch (_state)
                {
                    case State.Closed:
                        return false;
                    case State.Open:
                        if (time.GetUtcNow() < _until) return true;
                        _state = State.HalfOpen;
                        _until = time.GetUtcNow() + _coolDown;
                        return false;
                    default: // HalfOpen: trial in flight
                        if (time.GetUtcNow() < _until) return true;
                        _until = time.GetUtcNow() + _coolDown; // trial lost; allow another
                        return false;
                }
            }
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
