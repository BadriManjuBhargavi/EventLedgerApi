using System.Net;
using System.Text.Json;
using EventLedger.Automation.Clients;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>
/// Contract testing between Event Gateway (consumer) and Account Service (provider), both REAL.
///  * Consumer side: the real Account Service records exactly what the Gateway sent (path, method, headers, body);
///    we verify that against the agreed contract, and verify how the Gateway maps provider error statuses.
///  * Provider side (class below): the real Account Service must satisfy the executable response shapes in ExpectedResponses/.
/// </summary>
[TestClass]
[TestCategory("Contract")]
public class ContractTests : FaultTestBase
{
    // ---------------- consumer side: what the Gateway sends ----------------

    [TestMethod]
    public async Task GatewayRequest_ToAccountService_MatchesTheContract()
    {
        // Arrange
        var traceId = TestIds.NewTraceId();
        var payload = EventBuilder.New().Debit(42.50m).WithCurrency("EUR").WithTimestamp("2026-05-15T16:02:11+02:00").Build();

        // Act
        (await Gateway.SubmitEventAsync(payload, traceId)).ShouldHaveStatus(HttpStatusCode.Created);
        var request = (await Faults.RequestsAsync(payload.AccountId!, "transactions")).Should().ContainSingle().Subject;

        // Assert - method, path
        request.Method.Should().BeEquivalentTo("POST");
        request.Path.Should().Be($"/accounts/{payload.AccountId}/transactions");

        // Assert - required headers
        request.Header("Trace-ID").Should().Be(traceId);
        request.Header("Content-Type").Should().StartWith("application/json");
        request.Header("Accept").Should().Contain("application/json");

        // Assert - payload: exactly the agreed properties with the agreed values
        using var body = JsonDocument.Parse(request.Body!);
        body.RootElement.EnumerateObject().Select(p => p.Name).Should()
            .BeEquivalentTo("eventId", "type", "amount", "currency", "eventTimestamp");
        body.RootElement.GetProperty("eventId").GetString().Should().Be(payload.EventId);
        body.RootElement.GetProperty("type").GetString().Should().Be("DEBIT");
        body.RootElement.GetProperty("amount").GetDecimal().Should().Be(42.50m);
        body.RootElement.GetProperty("currency").GetString().Should().Be("EUR");
        body.RootElement.GetProperty("eventTimestamp").GetString().Should().Be("2026-05-15T14:02:11Z",
            "timestamps are normalised to UTC before crossing the service boundary");
    }

    [TestMethod]
    public async Task GatewayRequest_ForCredit_UsesTypeCreditAndPositiveAmount()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(7m).Build();

        // Act
        await Gateway.SubmitEventAsync(payload);
        var request = (await Faults.RequestsAsync(payload.AccountId!, "transactions")).Should().ContainSingle().Subject;

        // Assert
        using var body = JsonDocument.Parse(request.Body!);
        body.RootElement.GetProperty("type").GetString().Should().Be("CREDIT");
        body.RootElement.GetProperty("amount").GetDecimal().Should().BePositive();
    }

    [TestMethod]
    public async Task GatewayRequest_ForBalance_UsesGetOnTheBalanceResource()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(10m).Build();
        await SubmitExpectingCreatedAsync(payload);
        var traceId = TestIds.NewTraceId();

        // Act
        await Gateway.GetBalanceAsync(payload.AccountId!, traceId);
        var request = (await Faults.RequestsAsync(payload.AccountId!, "balance")).Should().ContainSingle().Subject;

        // Assert
        request.Method.Should().BeEquivalentTo("GET");
        request.Path.Should().Be($"/accounts/{payload.AccountId}/balance");
        request.Header("Trace-ID").Should().Be(traceId);
    }

    [TestMethod]
    [DataRow(400, 422, "TRANSACTION_REJECTED")]
    [DataRow(409, 422, "TRANSACTION_REJECTED")]
    [DataRow(422, 422, "TRANSACTION_REJECTED")]
    [DataRow(404, 422, "TRANSACTION_REJECTED")]
    [DataRow(408, 503, "DOWNSTREAM_UNAVAILABLE")]
    [DataRow(429, 503, "DOWNSTREAM_UNAVAILABLE")]
    [DataRow(500, 503, "DOWNSTREAM_UNAVAILABLE")]
    [DataRow(503, 503, "DOWNSTREAM_UNAVAILABLE")]
    public async Task Gateway_MapsProviderStatusCodesAsDocumented(int providerStatus, int expectedGatewayStatus, string expectedCode)
    {
        // Arrange
        var payload = EventBuilder.New().Build();
        await Faults.FailWithStatusAsync(payload.AccountId!, providerStatus);

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError((HttpStatusCode)expectedGatewayStatus, expectedCode);
        response.ShouldMatchShape("error-response.json");
    }

    [TestMethod]
    public async Task Gateway_PublicEventResponses_MatchTheDocumentedShape()
    {
        // Arrange
        var payload = EventBuilder.New().Build();

        // Act
        var created = await Gateway.SubmitEventAsync(payload);
        var replay = await Gateway.SubmitEventAsync(payload);
        var fetched = await Gateway.GetEventAsync(payload.EventId!);

        // Assert
        created.ShouldHaveStatus(HttpStatusCode.Created).ShouldMatchShape("event-response.json");
        replay.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("event-response.json");
        fetched.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("event-response.json");
    }
}

/// <summary>Provider verification: the real Account Service against the executable contract (no mocks).</summary>
[TestClass]
[TestCategory("Contract")]
public class AccountServiceProviderContractTests : ApiTestBase
{
    [TestMethod]
    public async Task ApplyTransaction_Created_MatchesContract()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();

        // Act
        var response = await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(10m));

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created).ShouldMatchShape("transaction-response.json");
        response.Body<TransactionDto>().Duplicate.Should().BeFalse();
    }

    [TestMethod]
    public async Task ApplyTransaction_Duplicate_MatchesContract()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        var tx = TransactionPayload.Credit(10m);
        await Accounts.ApplyTransactionAsync(accountId, tx);

        // Act
        var response = await Accounts.ApplyTransactionAsync(accountId, tx);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("transaction-response.json");
        response.Body<TransactionDto>().Duplicate.Should().BeTrue();
    }

    [TestMethod]
    public async Task GetBalanceAndAccount_MatchContract()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(10m));

        // Act
        var balance = await Accounts.GetBalanceAsync(accountId);
        var account = await Accounts.GetAccountAsync(accountId);

        // Assert
        balance.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("balance-response.json");
        account.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("account-response.json");
    }

    [TestMethod]
    public async Task ErrorResponses_MatchContract()
    {
        // Arrange / Act
        var validation = await Accounts.ApplyRawAsync(TestIds.NewAccountId(), "{}");
        var notFound = await Accounts.GetBalanceAsync(TestIds.NewAccountId("ghost"));
        var malformed = await Accounts.ApplyRawAsync(TestIds.NewAccountId(), "{ nope");

        // Assert
        validation.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR").Errors.Should().NotBeEmpty();
        validation.ShouldMatchShape("error-response.json");
        notFound.ShouldBeError(HttpStatusCode.NotFound, "ACCOUNT_NOT_FOUND");
        notFound.ShouldMatchShape("error-response.json");
        malformed.ShouldBeError(HttpStatusCode.BadRequest, "MALFORMED_JSON");
    }

    [TestMethod]
    public async Task Gateway_ErrorResponses_MatchContract()
    {
        // Arrange / Act
        var invalid = await Gateway.SubmitEventAsync(EventBuilder.New().WithAmount(-1m).Build());
        var notFound = await Gateway.GetEventAsync(TestIds.NewEventId("none"));

        // Assert
        invalid.ShouldMatchShape("error-response.json");
        notFound.ShouldMatchShape("error-response.json");
    }
}
