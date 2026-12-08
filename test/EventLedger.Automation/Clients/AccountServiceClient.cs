using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using RestSharp;

namespace EventLedger.Automation.Clients;

/// <summary>Typed client for the (internal) Account Service API. Used for direct provider tests and state verification.</summary>
public sealed class AccountServiceClient(string baseUrl) : BaseApiClient(baseUrl)
{
    public Task<ApiResponse> ApplyTransactionAsync(string accountId, object payload, string? traceId = null) =>
        SendAsync(Method.Post, $"accounts/{Uri.EscapeDataString(accountId)}/transactions", Json.Serialize(payload), traceId);

    public Task<ApiResponse> ApplyRawAsync(string accountId, string rawBody) =>
        SendAsync(Method.Post, $"accounts/{Uri.EscapeDataString(accountId)}/transactions", rawBody);

    public Task<ApiResponse> GetBalanceAsync(string accountId, string? traceId = null) =>
        SendAsync(Method.Get, $"accounts/{Uri.EscapeDataString(accountId)}/balance", traceId: traceId);

    public Task<ApiResponse> GetAccountAsync(string accountId, string? traceId = null) =>
        SendAsync(Method.Get, $"accounts/{Uri.EscapeDataString(accountId)}", traceId: traceId);

    public Task<ApiResponse> GetHealthAsync() => SendAsync(Method.Get, "health");

    public Task<ApiResponse> GetMetricsAsync() => SendAsync(Method.Get, "metrics");

    // ---- test-support endpoints (fault injection + request journal); 404 unless FaultInjection:Enabled ----
    public Task<ApiResponse> SetFaultAsync(FaultRequest fault) => SendAsync(Method.Put, "admin/faults", Json.Serialize(fault));

    public Task<ApiResponse> ClearFaultAsync(string accountId) =>
        SendAsync(Method.Delete, $"admin/faults/{Uri.EscapeDataString(accountId)}");

    public Task<ApiResponse> ClearAllFaultsAsync() => SendAsync(Method.Delete, "admin/faults");

    public Task<ApiResponse> GetRecordedRequestsAsync(string accountId) =>
        SendAsync(Method.Get, $"admin/requests?accountId={Uri.EscapeDataString(accountId)}");

    public Task<ApiResponse> GetSwaggerAsync() => SendAsync(Method.Get, "swagger/v1/swagger.json");

    public async Task<Dictionary<string, double>> ReadMetricsAsync()
    {
        var response = await GetMetricsAsync();
        return MetricsParser.Parse(response.Content);
    }
}

/// <summary>Request body of the Gateway -> Account Service contract.</summary>
public sealed class TransactionPayload
{
    public string? EventId { get; set; }
    public string? Type { get; set; }
    public decimal? Amount { get; set; }
    public string? Currency { get; set; }
    public string? EventTimestamp { get; set; }

    public static TransactionPayload Credit(decimal amount, string? eventId = null, string currency = "USD", string timestamp = "2026-05-15T10:00:00Z") =>
        new() { EventId = eventId ?? TestIds.NewEventId("tx"), Type = "CREDIT", Amount = amount, Currency = currency, EventTimestamp = timestamp };

    public static TransactionPayload Debit(decimal amount, string? eventId = null, string currency = "USD", string timestamp = "2026-05-15T10:00:00Z") =>
        new() { EventId = eventId ?? TestIds.NewEventId("tx"), Type = "DEBIT", Amount = amount, Currency = currency, EventTimestamp = timestamp };
}
