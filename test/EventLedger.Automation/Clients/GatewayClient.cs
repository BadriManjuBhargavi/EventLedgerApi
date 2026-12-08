using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using RestSharp;

namespace EventLedger.Automation.Clients;

/// <summary>Typed client for the public Event Gateway API.</summary>
public sealed class GatewayClient(string baseUrl) : BaseApiClient(baseUrl)
{
    public Task<ApiResponse> SubmitEventAsync(EventPayload payload, string? traceId = null) =>
        SendAsync(Method.Post, "events", Json.Serialize(payload), traceId);

    /// <summary>Sends an arbitrary body (used for malformed-JSON scenarios).</summary>
    public Task<ApiResponse> SubmitRawAsync(string rawBody, string? traceId = null) =>
        SendAsync(Method.Post, "events", rawBody, traceId);

    public Task<ApiResponse> GetEventAsync(string eventId, string? traceId = null) =>
        SendAsync(Method.Get, $"events/{Uri.EscapeDataString(eventId)}", traceId: traceId);

    public Task<ApiResponse> GetEventsByAccountAsync(string accountId, string? traceId = null) =>
        SendAsync(Method.Get, $"events?account={Uri.EscapeDataString(accountId)}", traceId: traceId);

    public Task<ApiResponse> GetEventsWithoutAccountAsync() => SendAsync(Method.Get, "events");

    public Task<ApiResponse> GetBalanceAsync(string accountId, string? traceId = null) =>
        SendAsync(Method.Get, $"accounts/{Uri.EscapeDataString(accountId)}/balance", traceId: traceId);

    public Task<ApiResponse> GetHealthAsync() => SendAsync(Method.Get, "health");

    public Task<ApiResponse> GetMetricsAsync() => SendAsync(Method.Get, "metrics");

    public Task<ApiResponse> GetSwaggerAsync() => SendAsync(Method.Get, "swagger/v1/swagger.json");

    public Task<ApiResponse> ResetCircuitAsync() => SendAsync(Method.Post, "admin/circuit/reset");

    public Task<ApiResponse> GetCircuitAsync() => SendAsync(Method.Get, "admin/circuit");

    public async Task<Dictionary<string, double>> ReadMetricsAsync()
    {
        var response = await GetMetricsAsync();
        return MetricsParser.Parse(response.Content);
    }
}
