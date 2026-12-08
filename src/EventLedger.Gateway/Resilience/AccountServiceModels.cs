namespace EventLedger.Gateway.Resilience;

/// <summary>Request contract: Gateway -> Account Service POST /accounts/{accountId}/transactions.</summary>
public sealed record AccountTransactionRequest(
    string EventId,
    string Type,
    decimal Amount,
    string Currency,
    string EventTimestamp);

public sealed record AccountTransactionResponse(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    string EventTimestamp,
    decimal Balance,
    bool Duplicate,
    string? AppliedAt);

/// <summary>Also the public response of GET /accounts/{accountId}/balance on the Gateway.</summary>
public sealed record AccountBalanceResponse(
    string AccountId,
    decimal Balance,
    string Currency,
    int TransactionCount,
    string? AsOf);
