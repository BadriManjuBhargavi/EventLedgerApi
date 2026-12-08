using System.Text.Json;
using EventLedger.Automation.Clients;
using EventLedger.Automation.Models;

namespace EventLedger.Automation.Helpers;

/// <summary>
/// Readable vocabulary for simulating dependency failures on the REAL Account Service
/// (no mocks, no stubs): every fault is scoped to one account, so tests stay isolated from each other.
///   FailWithStatusAsync  - the service answers with an HTTP error (500, 503, 422, ...)
///   DelayAsync           - the service is slow (use a delay longer than the Gateway timeout to force a timeout)
///   DropConnectionAsync  - the service is "down": the connection is dropped without any response
///   RespondWithBodyAsync - the service answers with an arbitrary (e.g. malformed) body
///   remaining: N         - only the first N calls are affected, afterwards the service behaves normally (recovery)
/// RequestsAsync returns what the real service received (headers, body, path) - used for trace and contract checks.
/// </summary>
public sealed class AccountFaults(AccountServiceClient accounts)
{
    public Task FailWithStatusAsync(string accountId, int statusCode, int remaining = -1,
        string code = "INJECTED_FAULT", string message = "injected failure", string operation = "any") =>
        SetAsync(new FaultRequest
        {
            AccountId = accountId,
            Operation = operation,
            StatusCode = statusCode,
            Body = JsonSerializer.Serialize(new { code, message }),
            Remaining = remaining
        });

    public Task DelayAsync(string accountId, TimeSpan delay, int remaining = -1, string operation = "any") =>
        SetAsync(new FaultRequest
        {
            AccountId = accountId,
            Operation = operation,
            DelayMs = (int)delay.TotalMilliseconds,
            Remaining = remaining
        });

    public Task DropConnectionAsync(string accountId, int remaining = -1, string operation = "any") =>
        SetAsync(new FaultRequest { AccountId = accountId, Operation = operation, Abort = true, Remaining = remaining });

    public Task RespondWithBodyAsync(string accountId, int statusCode, string body,
        string contentType = "application/json", int remaining = -1, string operation = "any") =>
        SetAsync(new FaultRequest
        {
            AccountId = accountId,
            Operation = operation,
            StatusCode = statusCode,
            Body = body,
            ContentType = contentType,
            Remaining = remaining
        });

    public async Task ClearAsync(string accountId) => EnsureEnabled(await accounts.ClearFaultAsync(accountId));

    public async Task ClearAllAsync() => EnsureEnabled(await accounts.ClearAllFaultsAsync());

    public async Task<IReadOnlyList<RecordedRequestDto>> RequestsAsync(string accountId, string? operation = null)
    {
        var response = await accounts.GetRecordedRequestsAsync(accountId);
        EnsureEnabled(response);
        var all = response.Body<List<RecordedRequestDto>>();
        return operation is null
            ? all
            : all.Where(r => string.Equals(r.Operation, operation, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    private async Task SetAsync(FaultRequest fault) => EnsureEnabled(await accounts.SetFaultAsync(fault));

    private static void EnsureEnabled(ApiResponse response)
    {
        if (!response.IsSuccess)
        {
            Assert.Fail("The Account Service test-support endpoints are not available. Start the stack from this repository's " +
                        "docker-compose.yml (FaultInjection__Enabled=true) or use the AccountService launch profile. " +
                        $"Response: {response.Describe()}");
        }
    }
}
