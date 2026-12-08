using System.Net;
using System.Text.Json;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>
/// Observability checked from the outside: the /metrics endpoints and the structured log files.
/// Counter assertions use before/after deltas so they stay valid however much data earlier tests created.
/// </summary>
[TestClass]
[TestCategory("Observability")]
public class ObservabilityTests : ApiTestBase
{
    [TestMethod]
    public async Task GatewayMetrics_ExposeTheCustomMetrics()
    {
        // Arrange / Act
        var response = await Gateway.GetMetricsAsync();

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK);
        var metrics = MetricsParser.Parse(response.Content);
        metrics.Keys.Should().Contain([
            "gateway_requests_total", "gateway_request_failures_total", "gateway_request_duration_ms_sum",
            "gateway_request_duration_ms_count", "gateway_downstream_calls_total", "gateway_downstream_failures_total",
            "gateway_events_created_total", "gateway_duplicate_events_total", "gateway_circuit_state"]);
    }

    [TestMethod]
    public async Task AccountServiceMetrics_ExposeTheCustomMetrics()
    {
        // Arrange / Act
        var metrics = await Accounts.ReadMetricsAsync();

        // Assert
        metrics.Keys.Should().Contain(["account_requests_total", "account_transactions_applied_total", "account_duplicate_transactions_total"]);
    }

    [TestMethod]
    public async Task RequestCountAndLatencyMetrics_IncreaseWithTraffic()
    {
        // Arrange
        var before = await Gateway.ReadMetricsAsync();

        // Act
        for (var i = 0; i < 3; i++) await Gateway.GetEventAsync(TestIds.NewEventId("m"));
        var after = await Gateway.ReadMetricsAsync();

        // Assert
        (after["gateway_requests_total"] - before["gateway_requests_total"]).Should().BeGreaterThanOrEqualTo(3);
        (after["gateway_request_duration_ms_count"] - before["gateway_request_duration_ms_count"]).Should().BeGreaterThanOrEqualTo(3);
        after["gateway_request_duration_ms_sum"].Should().BeGreaterThanOrEqualTo(before["gateway_request_duration_ms_sum"]);
    }

    [TestMethod]
    public async Task EventCreatedAndDuplicateCounters_FollowIdempotencyBehaviour()
    {
        // Arrange
        var before = await Gateway.ReadMetricsAsync();
        var payload = EventBuilder.New().Credit(5m).Build();

        // Act
        await SubmitExpectingCreatedAsync(payload);
        await Gateway.SubmitEventAsync(payload);
        await Gateway.SubmitEventAsync(payload);
        var after = await Gateway.ReadMetricsAsync();

        // Assert
        (after["gateway_events_created_total"] - before["gateway_events_created_total"]).Should().BeGreaterThanOrEqualTo(1);
        (after["gateway_duplicate_events_total"] - before["gateway_duplicate_events_total"]).Should().BeGreaterThanOrEqualTo(2);
    }

    [TestMethod]
    public async Task AccountServiceCounters_TrackAppliedAndDuplicateTransactions()
    {
        // Arrange
        var before = await Accounts.ReadMetricsAsync();
        var accountId = TestIds.NewAccountId();
        var tx = Clients.TransactionPayload.Credit(9m);

        // Act
        await Accounts.ApplyTransactionAsync(accountId, tx);
        await Accounts.ApplyTransactionAsync(accountId, tx);
        var after = await Accounts.ReadMetricsAsync();

        // Assert
        (after["account_transactions_applied_total"] - before["account_transactions_applied_total"]).Should().BeGreaterThanOrEqualTo(1);
        (after["account_duplicate_transactions_total"] - before["account_duplicate_transactions_total"]).Should().BeGreaterThanOrEqualTo(1);
    }

    [TestMethod]
    public async Task GatewayLogs_AreStructuredJsonWithTheRequiredFields()
    {
        // Arrange
        var path = LogReader.ResolveGatewayLog();
        if (path is null)
        {
            Assert.Inconclusive("Gateway log file is not reachable (see Automation:Logs).");
            return;
        }
        var traceId = TestIds.NewTraceId();

        // Act
        await SubmitExpectingCreatedAsync(EventBuilder.New().Build(), traceId);
        var entries = await Eventually.ResultAsync(() => Task.FromResult(LogReader.EntriesForTrace(path, traceId)),
            e => e.Count > 0, TimeSpan.FromSeconds(10), "log entries for the trace");

        // Assert
        foreach (var entry in entries)
        {
            foreach (var field in new[] { "timestamp", "level", "service", "traceId", "message" })
            {
                entry.TryGetProperty(field, out var value).Should().BeTrue("log line must contain '{0}': {1}", field, entry.GetRawText());
                value.ValueKind.Should().Be(JsonValueKind.String);
                value.GetString().Should().NotBeNullOrWhiteSpace();
            }
            entry.GetProperty("service").GetString().Should().Be("event-gateway");
            entry.GetProperty("traceId").GetString().Should().Be(traceId);
            DateTimeOffset.TryParse(entry.GetProperty("timestamp").GetString(), out _).Should().BeTrue();
        }
    }

    [TestMethod]
    public async Task AccountServiceLogs_AreStructuredJsonWithTheRequiredFields()
    {
        // Arrange
        var path = LogReader.ResolveAccountServiceLog();
        if (path is null)
        {
            Assert.Inconclusive("Account Service log file is not reachable (see Automation:Logs).");
            return;
        }
        var traceId = TestIds.NewTraceId();

        // Act
        await Accounts.ApplyTransactionAsync(TestIds.NewAccountId(), Clients.TransactionPayload.Credit(1m), traceId);
        var entries = await Eventually.ResultAsync(() => Task.FromResult(LogReader.EntriesForTrace(path, traceId)),
            e => e.Count > 0, TimeSpan.FromSeconds(10), "log entries for the trace");

        // Assert
        entries.Should().OnlyContain(e => e.GetProperty("service").GetString() == "account-service"
                                          && e.GetProperty("level").GetString() == "Information");
    }
}
