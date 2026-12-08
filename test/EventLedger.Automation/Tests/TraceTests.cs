using System.Net;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>
/// Distributed trace validation against the REAL services. Two complementary views of the same guarantee:
///  * wire level   - the real Account Service's request journal shows the exact Trace-ID header the Gateway sent,
///  * system level - the services' structured log files contain the same traceId (read via a read-only log mount).
/// </summary>
[TestClass]
[TestCategory("Trace")]
public class TraceTests : FaultTestBase
{
    private static readonly TimeSpan LogWait = TimeSpan.FromSeconds(10);

    [TestMethod]
    public async Task Gateway_EchoesTheCallersTraceIdOnTheResponse()
    {
        // Arrange
        var traceId = TestIds.NewTraceId();

        // Act
        var response = await Gateway.GetEventAsync(TestIds.NewEventId("none"), traceId);

        // Assert
        response.TraceId.Should().Be(traceId);
    }

    [TestMethod]
    public async Task Gateway_GeneratesATraceId_WhenTheCallerSendsNone()
    {
        // Arrange / Act
        var health = await Gateway.GetHealthAsync();
        var second = await Gateway.GetEventAsync(TestIds.NewEventId("none"));
        var third = await Gateway.GetEventAsync(TestIds.NewEventId("none"));

        // Assert
        health.TraceId.Should().NotBeNullOrWhiteSpace();
        second.TraceId.Should().NotBeNullOrWhiteSpace();
        third.TraceId.Should().NotBeNullOrWhiteSpace().And.NotBe(second.TraceId, "each request gets its own id");
    }

    [TestMethod]
    public async Task Gateway_ReplacesAnUnsafeTraceIdWithAGeneratedOne()
    {
        // Arrange
        var unsafeId = "bad id with spaces/and;chars";

        // Act
        var response = await Gateway.GetEventAsync(TestIds.NewEventId("none"), unsafeId);

        // Assert
        response.TraceId.Should().NotBeNullOrWhiteSpace().And.NotBe(unsafeId);
    }

    [TestMethod]
    public async Task AccountService_EchoesTheTraceId()
    {
        // Arrange
        var traceId = TestIds.NewTraceId();

        // Act
        var response = await Accounts.GetAccountAsync(TestIds.NewAccountId("none"), traceId);

        // Assert
        response.TraceId.Should().Be(traceId);
    }

    [TestMethod]
    public async Task Gateway_PropagatesTraceIdToTheAccountService_OnEventSubmission()
    {
        // Arrange
        var traceId = TestIds.NewTraceId();
        var payload = EventBuilder.New().Credit(10m).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload, traceId);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created);
        response.TraceId.Should().Be(traceId);
        var received = await Faults.RequestsAsync(payload.AccountId!, "transactions");
        received.Should().ContainSingle().Which.Header("Trace-ID").Should().Be(traceId);
    }

    [TestMethod]
    public async Task Gateway_PropagatesTraceIdToTheAccountService_OnBalanceLookup()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(1m).Build();
        await SubmitExpectingCreatedAsync(payload);
        var traceId = TestIds.NewTraceId();

        // Act
        var response = await Gateway.GetBalanceAsync(payload.AccountId!, traceId);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK);
        var received = await Faults.RequestsAsync(payload.AccountId!, "balance");
        received.Should().ContainSingle().Which.Header("Trace-ID").Should().Be(traceId);
    }

    [TestMethod]
    public async Task EveryRetryAttempt_CarriesTheSameTraceId()
    {
        // Arrange
        var traceId = TestIds.NewTraceId();
        var payload = EventBuilder.New().Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, 503);

        // Act
        await Gateway.SubmitEventAsync(payload, traceId);

        // Assert
        var received = await Faults.RequestsAsync(payload.AccountId!, "transactions");
        received.Should().HaveCount(Resilience.TotalAttempts);
        received.Should().OnlyContain(r => r.Header("Trace-ID") == traceId,
            "every attempt for {0} must carry {1}. Seen: {2}", payload.EventId, traceId,
            string.Join(" | ", received.Select(r => r.Header("Trace-ID"))));
    }

    [TestMethod]
    public async Task ErrorBodyFromDownstreamFailure_ContainsTheTraceId()
    {
        // Arrange
        var traceId = TestIds.NewTraceId();
        var payload = EventBuilder.New().Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, 500);

        // Act
        var response = await Gateway.SubmitEventAsync(payload, traceId);

        // Assert
        response.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_UNAVAILABLE").TraceId.Should().Be(traceId);
    }

    [TestMethod]
    public async Task SameTraceId_AppearsInStructuredLogsOfBothServices()
    {
        // Arrange
        var gatewayLog = LogReader.ResolveGatewayLog();
        var accountLog = LogReader.ResolveAccountServiceLog();
        if (gatewayLog is null || accountLog is null)
        {
            Assert.Inconclusive("Service log files are not reachable (see Automation:Logs in appsettings.json / docker-compose.tests.yml).");
            return;
        }

        var traceId = TestIds.NewTraceId();
        var payload = EventBuilder.New().Credit(33m).Build();

        // Act
        (await Gateway.SubmitEventAsync(payload, traceId)).ShouldHaveStatus(HttpStatusCode.Created);

        // Assert
        var gatewayEntries = await Eventually.ResultAsync(() => Task.FromResult(LogReader.EntriesForTrace(gatewayLog, traceId)),
            e => e.Count > 0, LogWait, "gateway log contains the trace");
        var accountEntries = await Eventually.ResultAsync(() => Task.FromResult(LogReader.EntriesForTrace(accountLog, traceId)),
            e => e.Count > 0, LogWait, "account-service log contains the trace");

        gatewayEntries.Should().OnlyContain(e => e.GetProperty("service").GetString() == "event-gateway");
        accountEntries.Should().OnlyContain(e => e.GetProperty("service").GetString() == "account-service");
        accountEntries.Select(e => e.GetProperty("message").GetString()).Should().Contain(m => m!.Contains("/transactions"),
            "the Account Service must log the downstream call under the propagated trace id");
    }
}
