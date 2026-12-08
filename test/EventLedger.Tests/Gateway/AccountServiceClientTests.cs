using EventLedger.Gateway.Observability;
using EventLedger.Gateway.Resilience;
using EventLedger.Tests.Common;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;

namespace EventLedger.Tests.Gateway;

[TestClass]
public class AccountServiceClientTests
{
    private const string TxOk =
        """{"eventId":"e1","accountId":"a1","type":"CREDIT","amount":100,"currency":"USD","eventTimestamp":"2026-05-15T10:00:00Z","balance":100,"duplicate":false,"appliedAt":"2026-05-15T10:00:01Z"}""";

    private static readonly AccountTransactionRequest Request =
        new("e1", "CREDIT", 100m, "USD", "2026-05-15T10:00:00Z");

    private static (AccountServiceClient Client, CircuitBreaker Breaker, MetricsRegistry Metrics) Create(
        StubHttpMessageHandler handler, int maxRetries = 2, int timeoutMs = 200, int threshold = 5)
    {
        var options = new AccountServiceOptions
        {
            BaseUrl = "http://account.test",
            TimeoutMs = timeoutMs,
            MaxRetries = maxRetries,
            RetryBaseDelayMs = 1
        };
        var http = new HttpClient(handler)
        {
            BaseAddress = new Uri("http://account.test/"),
            Timeout = Timeout.InfiniteTimeSpan
        };
        var breaker = new CircuitBreaker(threshold, TimeSpan.FromSeconds(30));
        var metrics = new MetricsRegistry();
        return (new AccountServiceClient(http, options, breaker, metrics, NullLogger<AccountServiceClient>.Instance), breaker, metrics);
    }

    [TestMethod]
    public async Task ApplyTransaction_TransientFailureThenSuccess_RetriesAndSucceeds()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, call, _) => Task.FromResult(
            call == 1 ? StubHttpMessageHandler.Json(503, "{}") : StubHttpMessageHandler.Json(201, TxOk)));
        var (client, _, metrics) = Create(handler);

        // Act
        var result = await client.ApplyTransactionAsync("a1", Request, "trace-1", CancellationToken.None);

        // Assert
        result.IsSuccess.Should().BeTrue();
        handler.Calls.Should().Be(2);
        metrics.GetCounter(MetricNames.DownstreamRetries).Should().Be(1);
    }

    [TestMethod]
    public async Task ApplyTransaction_AlwaysFailing_StopsAfterConfiguredAttempts()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(StubHttpMessageHandler.Json(500, "{}")));
        var (client, _, _) = Create(handler, maxRetries: 2);

        // Act
        var result = await client.ApplyTransactionAsync("a1", Request, "trace-1", CancellationToken.None);

        // Assert
        result.Kind.Should().Be(DownstreamFailureKind.Unavailable);
        handler.Calls.Should().Be(3);
    }

    [TestMethod]
    public async Task ApplyTransaction_ClientError_IsNotRetried()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(
            StubHttpMessageHandler.Json(422, """{"code":"CURRENCY_MISMATCH","message":"nope"}""")));
        var (client, _, _) = Create(handler);

        // Act
        var result = await client.ApplyTransactionAsync("a1", Request, "trace-1", CancellationToken.None);

        // Assert
        result.Kind.Should().Be(DownstreamFailureKind.Rejected);
        result.ErrorMessage.Should().Be("nope");
        handler.Calls.Should().Be(1);
    }

    [TestMethod]
    public async Task ApplyTransaction_SlowDownstream_ReturnsTimeoutInsteadOfHanging()
    {
        // Arrange
        var handler = new StubHttpMessageHandler(async (_, _, ct) =>
        {
            await Task.Delay(Timeout.Infinite, ct);
            return StubHttpMessageHandler.Json(200, "{}");
        });
        var (client, _, _) = Create(handler, maxRetries: 1, timeoutMs: 50);

        // Act
        var result = await client.ApplyTransactionAsync("a1", Request, "trace-1", CancellationToken.None);

        // Assert
        result.Kind.Should().Be(DownstreamFailureKind.Timeout);
        handler.Calls.Should().Be(2);
    }

    [TestMethod]
    public async Task ApplyTransaction_SendsTraceHeaderAndJsonBody()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(StubHttpMessageHandler.Json(201, TxOk)));
        var (client, _, _) = Create(handler);

        // Act
        await client.ApplyTransactionAsync("a1", Request, "trace-xyz", CancellationToken.None);

        // Assert
        var sent = handler.Requests.Single();
        sent.Headers.GetValues("Trace-ID").Should().ContainSingle().Which.Should().Be("trace-xyz");
        sent.Method.Should().Be(HttpMethod.Post);
        sent.RequestUri!.AbsolutePath.Should().Be("/accounts/a1/transactions");
    }

    [TestMethod]
    public async Task ApplyTransaction_AfterThresholdFailures_FailsFastWithoutCallingDownstream()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(StubHttpMessageHandler.Json(503, "{}")));
        var (client, breaker, metrics) = Create(handler, maxRetries: 0, threshold: 2);
        await client.ApplyTransactionAsync("a1", Request, "t", CancellationToken.None);
        await client.ApplyTransactionAsync("a1", Request, "t", CancellationToken.None);
        var callsBefore = handler.Calls;

        // Act
        var result = await client.ApplyTransactionAsync("a1", Request, "t", CancellationToken.None);

        // Assert
        breaker.State.Should().Be(CircuitState.Open);
        result.Kind.Should().Be(DownstreamFailureKind.CircuitOpen);
        handler.Calls.Should().Be(callsBefore);
        metrics.GetCounter(MetricNames.CircuitOpenRejections).Should().Be(1);
    }

    [TestMethod]
    public async Task GetBalance_Unknown_ReturnsNotFound()
    {
        // Arrange
        var handler = new StubHttpMessageHandler((_, _, _) => Task.FromResult(
            StubHttpMessageHandler.Json(404, """{"code":"ACCOUNT_NOT_FOUND","message":"missing"}""")));
        var (client, _, _) = Create(handler);

        // Act
        var result = await client.GetBalanceAsync("a1", "t", CancellationToken.None);

        // Assert
        result.Kind.Should().Be(DownstreamFailureKind.NotFound);
    }
}
