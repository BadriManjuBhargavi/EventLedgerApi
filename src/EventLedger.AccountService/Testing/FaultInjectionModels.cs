namespace EventLedger.AccountService.Testing;

public sealed class FaultInjectionOptions
{
    /// <summary>Master switch. Off by default; enabled only in test environments (docker-compose / launch profile).</summary>
    public bool Enabled { get; set; }
}

/// <summary>
/// A fault that the REAL Account Service applies to requests for ONE account (scoped by accountId, so tests that
/// use their own unique account can never disturb each other).
/// Behaviour order: delay -> (abort the connection | answer with StatusCode/Body | continue normally).
/// </summary>
public sealed class FaultRule
{
    public string? AccountId { get; set; }

    /// <summary>"any" | "transactions" | "balance" | "account".</summary>
    public string? Operation { get; set; } = "any";

    /// <summary>When set, the service answers with this HTTP status instead of running the real handler.</summary>
    public int? StatusCode { get; set; }

    public string? Body { get; set; }

    public string? ContentType { get; set; }

    /// <summary>Artificial latency before the fault is applied (simulates a slow dependency).</summary>
    public int DelayMs { get; set; }

    /// <summary>Drops the TCP connection without a response (simulates a crashed / unreachable service).</summary>
    public bool Abort { get; set; }

    /// <summary>How many matching requests the fault applies to; -1 = until cleared. After that the service behaves normally (recovery).</summary>
    public int Remaining { get; set; } = -1;

    public FaultRule Clone() => (FaultRule)MemberwiseClone();
}

/// <summary>One request received by the Account Service (the "journal" tests use to inspect what the Gateway really sent).</summary>
public sealed record RecordedRequest(
    string Timestamp,
    string Method,
    string Path,
    string AccountId,
    string Operation,
    Dictionary<string, string> Headers,
    string? Body,
    int? FaultStatus);
