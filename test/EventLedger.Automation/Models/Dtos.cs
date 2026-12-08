using System.Text.Json;

namespace EventLedger.Automation.Models;

/// <summary>Request payload (mutable so builders/tests can corrupt individual fields).</summary>
public sealed class EventPayload
{
    public string? EventId { get; set; }
    public string? AccountId { get; set; }
    public string? Type { get; set; }
    public decimal? Amount { get; set; }
    public string? Currency { get; set; }
    public string? EventTimestamp { get; set; }
    public Dictionary<string, object?>? Metadata { get; set; }
}

public sealed record EventDto(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    string EventTimestamp,
    JsonElement? Metadata,
    string Status,
    string? FailureReason,
    string ReceivedAt,
    string? ProcessedAt);

public sealed record FieldErrorDto(string Field, string Message);

public sealed record ErrorDto(string Code, string Message, string? TraceId, List<FieldErrorDto>? Errors);

public sealed record BalanceDto(string AccountId, decimal Balance, string Currency, int TransactionCount, string? AsOf);

public sealed record AccountDto(
    string AccountId,
    string Currency,
    decimal Balance,
    int TransactionCount,
    string? LastEventTimestamp,
    string CreatedAt,
    string UpdatedAt);

public sealed record TransactionDto(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    string EventTimestamp,
    decimal Balance,
    bool Duplicate,
    string AppliedAt);

public sealed record HealthDto(string Status, string Service, string Timestamp);

/// <summary>Fault to activate on the real Account Service for one account (test-support endpoint PUT /admin/faults).</summary>
public sealed class FaultRequest
{
    public string? AccountId { get; set; }
    public string? Operation { get; set; } = "any";
    public int? StatusCode { get; set; }
    public string? Body { get; set; }
    public string? ContentType { get; set; }
    public int DelayMs { get; set; }
    public bool Abort { get; set; }
    public int Remaining { get; set; } = -1;
}

/// <summary>A request the real Account Service received (journal), e.g. the Gateway's downstream call.</summary>
public sealed record RecordedRequestDto(
    string Timestamp,
    string Method,
    string Path,
    string AccountId,
    string Operation,
    Dictionary<string, string> Headers,
    string? Body,
    int? FaultStatus)
{
    public string? Header(string name) =>
        Headers.FirstOrDefault(h => string.Equals(h.Key, name, StringComparison.OrdinalIgnoreCase)).Value;
}
