namespace EventLedger.Gateway.Resilience;

public interface IAccountServiceClient
{
    Task<DownstreamResult<AccountTransactionResponse>> ApplyTransactionAsync(
        string accountId, AccountTransactionRequest request, string traceId, CancellationToken ct);

    Task<DownstreamResult<AccountBalanceResponse>> GetBalanceAsync(
        string accountId, string traceId, CancellationToken ct);
}
