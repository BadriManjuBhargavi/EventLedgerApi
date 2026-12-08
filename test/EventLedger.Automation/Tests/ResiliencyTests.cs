using System.Net;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>
/// Gateway resilience: timeout + retry with exponential backoff + circuit breaker, verified against the REAL
/// Event Gateway and the REAL Account Service. Failures (HTTP 500/503, slow responses, recovery) are produced by the
/// Account Service's test-only fault injection, scoped to the account the test created.
/// Verified outcomes: no hang, no leaked exception, no unexplained 500, a deliberate 503 with a meaningful body, and recovery.
/// The number of attempts is read from what the real Account Service actually received (its request journal).
/// </summary>
[TestClass]
[TestCategory("Resiliency")]
public class ResiliencyTests : FaultTestBase
{
    private async Task<int> AttemptsAsync(string accountId, string operation = "transactions") =>
        (await Faults.RequestsAsync(accountId, operation)).Count;

    /// <summary>Opens the circuit: threshold failed calls against a faulty account. Returns that faulty account id.</summary>
    private async Task<string> OpenCircuitAsync()
    {
        var faultyAccount = TestIds.NewAccountId("faulty");
        await Faults.FailWithStatusAsync(faultyAccount, 503);
        for (var i = 0; i < Resilience.CircuitFailureThreshold; i++)
        {
            var failed = await Gateway.SubmitEventAsync(EventBuilder.New(faultyAccount).Build());
            failed.ShouldHaveStatus(HttpStatusCode.ServiceUnavailable);
        }
        return faultyAccount;
    }

    [TestMethod]
    [DataRow(500)]
    [DataRow(502)]
    [DataRow(503)]
    [DataRow(504)]
    public async Task AccountServiceServerError_IsRetriedThenReturns503WithoutLeakingDetails(int downstreamStatus)
    {
        // Arrange
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, downstreamStatus);

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_UNAVAILABLE");
        response.ShouldContainNoStackTrace();
        response.Header("Retry-After").Should().NotBeNullOrEmpty();
        response.Elapsed.Should().BeLessThan(MaxExpectedDuration, "the gateway must not hang");
        (await AttemptsAsync(payload.AccountId!)).Should().Be(Resilience.TotalAttempts,
            "1 initial attempt + {0} retries", Resilience.MaxRetries);
    }

    [TestMethod]
    public async Task SlowAccountService_TimesOutAndReturns503InsteadOfHanging()
    {
        // Arrange - the real Account Service answers slower than the Gateway's per-attempt timeout
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.DelayAsync(payload.AccountId!, TimeSpan.FromMilliseconds(Resilience.TimeoutMs + 1500));

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_TIMEOUT");
        response.ShouldContainNoStackTrace();
        response.Elapsed.Should().BeLessThan(MaxExpectedDuration);
        response.Elapsed.Should().BeGreaterThanOrEqualTo(TimeSpan.FromMilliseconds(Resilience.TimeoutMs),
            "the gateway waited for at least one full attempt timeout");
        (await AttemptsAsync(payload.AccountId!)).Should().Be(Resilience.TotalAttempts);
    }

    [TestMethod]
    public async Task TransientFailure_IsRetriedAndTheRequestSucceeds()
    {
        // Arrange - the first call fails with 503, every later call is handled normally by the real service
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, 503, remaining: 1);

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created);
        response.Body<EventDto>().Status.Should().Be("APPLIED");
        (await AttemptsAsync(payload.AccountId!)).Should().Be(2);
        await AssertBalanceAsync(payload.AccountId!, 100m);   // really applied, exactly once, by the real Account Service
    }

    [TestMethod]
    public async Task FailuresUpToTheRetryLimit_StillSucceedOnTheLastAttempt()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, 503, remaining: Resilience.MaxRetries);

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created);
        (await AttemptsAsync(payload.AccountId!)).Should().Be(Resilience.TotalAttempts);
        await AssertBalanceAsync(payload.AccountId!, 100m);
    }

    [TestMethod]
    public async Task OneMoreFailureThanTheRetryBudget_Returns503ThenResubmissionSucceeds()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, 503, remaining: Resilience.TotalAttempts);

        // Act
        var first = await Gateway.SubmitEventAsync(payload);
        var second = await Gateway.SubmitEventAsync(payload);   // the fault is used up: the service has "recovered"

        // Assert
        first.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_UNAVAILABLE");
        second.ShouldHaveStatus(HttpStatusCode.Created);
        await AssertBalanceAsync(payload.AccountId!, 100m);
    }

    [TestMethod]
    [DataRow(400)]
    [DataRow(409)]
    [DataRow(422)]
    public async Task AccountServiceRejection_IsNotRetriedAndMapsTo422(int downstreamStatus)
    {
        // Arrange
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, downstreamStatus, code: "CURRENCY_MISMATCH", message: "nope");

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        var error = response.ShouldBeError(HttpStatusCode.UnprocessableEntity, "TRANSACTION_REJECTED");
        error.Message.Should().Contain("nope");
        (await AttemptsAsync(payload.AccountId!)).Should().Be(1, "client errors are never retried");
    }

    [TestMethod]
    public async Task GarbageResponseFromAccountService_ReturnsControlled503Not500()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.RespondWithBodyAsync(payload.AccountId!, 200, "<html>definitely not json</html>", "text/html");

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_INVALID_RESPONSE");
        response.ShouldContainNoStackTrace();
    }

    [TestMethod]
    public async Task DroppedConnection_IsRetriedThenReturns503()
    {
        // Arrange - the service "crashes": the connection is dropped without any response
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.DropConnectionAsync(payload.AccountId!);

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_UNAVAILABLE");
        response.ShouldContainNoStackTrace();
        (await AttemptsAsync(payload.AccountId!)).Should().Be(Resilience.TotalAttempts);
    }

    [TestMethod]
    public async Task FailedEvent_IsRecordedAsFailedAndCanBeRetrievedWithItsReason()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, 503);
        await Gateway.SubmitEventAsync(payload);

        // Act
        var response = await Gateway.GetEventAsync(payload.EventId!);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK);
        var stored = response.Body<EventDto>();
        stored.Status.Should().Be("FAILED");
        stored.FailureReason.Should().NotBeNullOrWhiteSpace();
        (await GetEventsAsync(payload.AccountId!)).Should().BeEmpty("a failed event is not part of the applied ledger");

        // The fault applies to every call for this account - including direct calls to the Account Service - so remove it
        // before inspecting the real state: the Account Service must never have applied the failed transaction.
        await Faults.ClearAsync(payload.AccountId!);
        (await Accounts.GetAccountAsync(payload.AccountId!)).ShouldHaveStatus(HttpStatusCode.NotFound);
    }

    [TestMethod]
    public async Task AfterOutage_ResubmittingTheSameEventSucceeds()
    {
        // Arrange - outage
        var payload = EventBuilder.New().Credit(100m).Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, 503);
        (await Gateway.SubmitEventAsync(payload)).ShouldHaveStatus(HttpStatusCode.ServiceUnavailable);

        // Act - recovery: the Account Service is healthy again
        await Faults.ClearAsync(payload.AccountId!);
        var retry = await Gateway.SubmitEventAsync(payload);

        // Assert
        retry.ShouldHaveStatus(HttpStatusCode.Created);
        (await Gateway.GetEventAsync(payload.EventId!)).Body<EventDto>().Status.Should().Be("APPLIED");
        (await GetEventsAsync(payload.AccountId!)).Should().ContainSingle();
        await AssertBalanceAsync(payload.AccountId!, 100m);
    }

    [TestMethod]
    public async Task ConsecutiveFailures_OpenTheCircuitAndLaterCallsFailFast()
    {
        // Arrange - the circuit is open after N failed calls against a faulty account
        await OpenCircuitAsync();
        var healthyPayload = EventBuilder.New().Credit(50m).Build();
        var callsBefore = await CounterAsync("gateway_downstream_calls_total");
        var rejectionsBefore = await CounterAsync("gateway_circuit_open_rejections_total");

        // Act - even a request for a perfectly healthy account is rejected immediately (the breaker protects the dependency)
        var response = await Gateway.SubmitEventAsync(healthyPayload);

        // Assert
        response.ShouldBeError(HttpStatusCode.ServiceUnavailable, "CIRCUIT_OPEN");
        response.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(Resilience.TimeoutMs), "an open circuit answers immediately");
        (await AttemptsAsync(healthyPayload.AccountId!)).Should().Be(0, "no call reaches the Account Service while the circuit is open");
        (await CounterAsync("gateway_downstream_calls_total")).Should().Be(callsBefore);
        (await CounterAsync("gateway_circuit_open_rejections_total")).Should().Be(rejectionsBefore + 1);
        (await CounterAsync("gateway_circuit_state")).Should().Be(2, "2 == Open");
        (await Gateway.GetCircuitAsync()).JsonBody().GetProperty("state").GetString().Should().Be("Open");
    }

    [TestMethod]
    public async Task OpenCircuit_RecoversAutomaticallyOnceTheAccountServiceIsHealthy()
    {
        // Arrange - open the circuit, then the Account Service recovers
        var faultyAccount = await OpenCircuitAsync();
        await Faults.ClearAsync(faultyAccount);

        // Act - keep trying until the half-open probe is admitted after the break duration
        var recovered = await Eventually.ResultAsync(
            () => Gateway.SubmitEventAsync(EventBuilder.New().Build()),
            r => r.StatusCode == HttpStatusCode.Created,
            TimeSpan.FromMilliseconds(Resilience.CircuitBreakDurationMs + 8000),
            "the gateway recovers after the break duration", TimeSpan.FromMilliseconds(300));

        // Assert
        recovered.ShouldHaveStatus(HttpStatusCode.Created);
        (await CounterAsync("gateway_circuit_state")).Should().Be(0, "0 == Closed");
        (await Gateway.SubmitEventAsync(EventBuilder.New().Build())).ShouldHaveStatus(HttpStatusCode.Created);
    }

    [TestMethod]
    public async Task HalfOpenProbeThatFails_ReopensTheCircuit()
    {
        // Arrange - open the circuit and let the break elapse while the service stays broken
        var faultyAccount = await OpenCircuitAsync();
        await Task.Delay(Resilience.CircuitBreakDurationMs + 500);

        // Act - the probe fails
        var probe = await Gateway.SubmitEventAsync(EventBuilder.New(faultyAccount).Build());
        var next = await Gateway.SubmitEventAsync(EventBuilder.New().Build());

        // Assert
        probe.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_UNAVAILABLE");
        next.ShouldBeError(HttpStatusCode.ServiceUnavailable, "CIRCUIT_OPEN");
    }

    [TestMethod]
    public async Task Metrics_CountDownstreamFailuresRetriesAndRequestFailures()
    {
        // Arrange
        var payload = EventBuilder.New().Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, 500);
        var failuresBefore = await CounterAsync("gateway_downstream_failures_total");
        var requestFailuresBefore = await CounterAsync("gateway_request_failures_total");
        var retriesBefore = await CounterAsync("gateway_downstream_retries_total");

        // Act
        await Gateway.SubmitEventAsync(payload);

        // Assert
        (await CounterAsync("gateway_downstream_failures_total") - failuresBefore).Should().Be(Resilience.TotalAttempts);
        (await CounterAsync("gateway_downstream_retries_total") - retriesBefore).Should().Be(Resilience.MaxRetries);
        (await CounterAsync("gateway_request_failures_total") - requestFailuresBefore).Should().Be(1);
    }

    [TestMethod]
    public async Task BalanceLookup_MapsDownstreamOutcomesDeliberately()
    {
        // Arrange - a real account with a real balance
        var payload = EventBuilder.New().Credit(321.5m).Build();
        await SubmitExpectingCreatedAsync(payload);

        // Act / Assert - 200 from the real service
        var ok = await Gateway.GetBalanceAsync(payload.AccountId!);
        ok.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("balance-response.json");
        ok.Body<BalanceDto>().Balance.Should().Be(321.5m);

        // 404 from the real service passes through as ACCOUNT_NOT_FOUND
        (await Gateway.GetBalanceAsync(TestIds.NewAccountId("ghost"))).ShouldBeError(HttpStatusCode.NotFound, "ACCOUNT_NOT_FOUND");

        // 500 on the balance operation becomes a controlled 503
        await Faults.FailWithStatusAsync(payload.AccountId!, 500, operation: "balance");
        (await Gateway.GetBalanceAsync(payload.AccountId!)).ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_UNAVAILABLE");
    }

    [TestMethod]
    public async Task AdminCircuitEndpoint_ReportsClosedAfterReset()
    {
        // Arrange / Act
        var response = await Gateway.GetCircuitAsync();

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK);
        response.JsonBody().GetProperty("state").GetString().Should().Be("Closed");
    }
}
