namespace EventLedger.Gateway.Resilience;

public sealed class AccountServiceOptions
{
    public const string SectionName = "AccountService";

    public string BaseUrl { get; set; } = "http://localhost:5001";

    /// <summary>Per-attempt timeout.</summary>
    public int TimeoutMs { get; set; } = 2000;

    /// <summary>Retries after the first attempt (total attempts = 1 + MaxRetries).</summary>
    public int MaxRetries { get; set; } = 2;

    /// <summary>Exponential backoff: delay = base * 2^(attempt-1).</summary>
    public int RetryBaseDelayMs { get; set; } = 100;

    /// <summary>Enables POST /admin/circuit/reset. Intended for test environments only.</summary>
    public bool AllowAdminReset { get; set; }

    public CircuitBreakerOptions CircuitBreaker { get; set; } = new();
}

public sealed class CircuitBreakerOptions
{
    /// <summary>Consecutive failed downstream calls (after retries) before the circuit opens.</summary>
    public int FailureThreshold { get; set; } = 5;

    public int BreakDurationMs { get; set; } = 10000;
}
