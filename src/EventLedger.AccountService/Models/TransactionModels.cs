using EventLedger.AccountService.Infrastructure;

namespace EventLedger.AccountService.Models;

/// <summary>Contract with the Gateway: POST /accounts/{accountId}/transactions.</summary>
public sealed class ApplyTransactionRequest
{
    public string? EventId { get; set; }
    public string? Type { get; set; }
    public decimal? Amount { get; set; }
    public string? Currency { get; set; }
    public string? EventTimestamp { get; set; }
}

public sealed record ValidatedTransaction(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    DateTimeOffset EventTimestamp)
{
    /// <summary>Credits add, debits subtract. Balance = sum of signed amounts, hence independent of arrival order.</summary>
    public decimal SignedAmount => Type == "CREDIT" ? Amount : -Amount;
}

public sealed record StoredTransaction(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    DateTimeOffset EventTimestamp,
    DateTimeOffset AppliedAt);

public sealed record AccountSnapshot(
    string AccountId,
    string Currency,
    decimal Balance,
    int TransactionCount,
    DateTimeOffset? LastEventTimestamp,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record TransactionResponse(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    string EventTimestamp,
    decimal Balance,
    bool Duplicate,
    string AppliedAt)
{
    public static TransactionResponse From(StoredTransaction t, AccountSnapshot account, bool duplicate) =>
        new(t.EventId, t.AccountId, t.Type, t.Amount, t.Currency, TimeFormat.ToIso(t.EventTimestamp),
            account.Balance, duplicate, TimeFormat.ToIso(t.AppliedAt));
}

public sealed record BalanceResponse(
    string AccountId,
    decimal Balance,
    string Currency,
    int TransactionCount,
    string AsOf)
{
    public static BalanceResponse From(AccountSnapshot a) =>
        new(a.AccountId, a.Balance, a.Currency, a.TransactionCount, TimeFormat.ToIso(a.UpdatedAt));
}

public sealed record AccountResponse(
    string AccountId,
    string Currency,
    decimal Balance,
    int TransactionCount,
    string? LastEventTimestamp,
    string CreatedAt,
    string UpdatedAt)
{
    public static AccountResponse From(AccountSnapshot a) =>
        new(a.AccountId, a.Currency, a.Balance, a.TransactionCount,
            a.LastEventTimestamp is null ? null : TimeFormat.ToIso(a.LastEventTimestamp.Value),
            TimeFormat.ToIso(a.CreatedAt), TimeFormat.ToIso(a.UpdatedAt));
}
