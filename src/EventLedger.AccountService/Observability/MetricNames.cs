namespace EventLedger.AccountService.Observability;

public static class MetricNames
{
    public const string Requests = "account_requests_total";
    public const string RequestFailures = "account_request_failures_total";
    public const string RequestDurationMsSum = "account_request_duration_ms_sum";
    public const string RequestDurationMsCount = "account_request_duration_ms_count";
    public const string TransactionsApplied = "account_transactions_applied_total";
    public const string DuplicateTransactions = "account_duplicate_transactions_total";
    public const string RejectedTransactions = "account_rejected_transactions_total";

    public static readonly string[] Counters =
    [
        Requests, RequestFailures, RequestDurationMsSum, RequestDurationMsCount,
        TransactionsApplied, DuplicateTransactions, RejectedTransactions
    ];
}
