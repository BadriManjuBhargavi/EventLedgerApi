namespace EventLedger.Gateway.Resilience;

/// <summary>Numeric values double as the value of the gateway_circuit_state gauge.</summary>
public enum CircuitState
{
    Closed = 0,
    HalfOpen = 1,
    Open = 2
}

public interface ICircuitBreaker
{
    CircuitState State { get; }

    /// <summary>True when a call may proceed. When Open and the break has elapsed, a single probe is admitted.</summary>
    bool TryAcquire();

    void RecordSuccess();

    void RecordFailure();

    /// <summary>Releases a half-open probe slot without judging the outcome (e.g. caller cancelled).</summary>
    void Abandon();

    void Reset();
}

public sealed class CircuitBreaker : ICircuitBreaker
{
    private readonly int _failureThreshold;
    private readonly TimeSpan _breakDuration;
    private readonly TimeProvider _time;
    private readonly object _gate = new();

    private CircuitState _state = CircuitState.Closed;
    private int _consecutiveFailures;
    private DateTimeOffset _openedAt;
    private bool _probeInFlight;

    public CircuitBreaker(int failureThreshold, TimeSpan breakDuration, TimeProvider? timeProvider = null)
    {
        _failureThreshold = Math.Max(1, failureThreshold);
        _breakDuration = breakDuration;
        _time = timeProvider ?? TimeProvider.System;
    }

    public CircuitState State
    {
        get { lock (_gate) { return _state; } }
    }

    public bool TryAcquire()
    {
        lock (_gate)
        {
            switch (_state)
            {
                case CircuitState.Closed:
                    return true;

                case CircuitState.Open:
                    if (_time.GetUtcNow() - _openedAt >= _breakDuration)
                    {
                        _state = CircuitState.HalfOpen;
                        _probeInFlight = true;
                        return true;
                    }
                    return false;

                default: // HalfOpen: exactly one probe at a time
                    if (_probeInFlight)
                    {
                        return false;
                    }
                    _probeInFlight = true;
                    return true;
            }
        }
    }

    public void RecordSuccess()
    {
        lock (_gate)
        {
            _consecutiveFailures = 0;
            _probeInFlight = false;
            _state = CircuitState.Closed;
        }
    }

    public void RecordFailure()
    {
        lock (_gate)
        {
            _probeInFlight = false;
            if (_state == CircuitState.HalfOpen)
            {
                Open();
                return;
            }

            _consecutiveFailures++;
            if (_consecutiveFailures >= _failureThreshold)
            {
                Open();
            }
        }
    }

    public void Abandon()
    {
        lock (_gate)
        {
            _probeInFlight = false;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _state = CircuitState.Closed;
            _consecutiveFailures = 0;
            _probeInFlight = false;
        }
    }

    private void Open()
    {
        _state = CircuitState.Open;
        _openedAt = _time.GetUtcNow();
    }
}
