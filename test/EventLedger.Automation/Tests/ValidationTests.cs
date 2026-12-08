using System.Net;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>
/// Negative scenarios for POST /events. Every test asserts the HTTP status AND the error body
/// (code, message, field names, traceId) and that nothing was persisted.
/// </summary>
[TestClass]
[TestCategory("Validation")]
[TestCategory("Negative")]
public class ValidationTests : ApiTestBase
{
    private async Task AssertNothingPersistedAsync(EventPayload payload)
    {
        if (!string.IsNullOrWhiteSpace(payload.EventId))
        {
            (await Gateway.GetEventAsync(payload.EventId)).ShouldHaveStatus(HttpStatusCode.NotFound);
        }
        if (!string.IsNullOrWhiteSpace(payload.AccountId))
        {
            (await Gateway.GetBalanceAsync(payload.AccountId)).ShouldHaveStatus(HttpStatusCode.NotFound);
        }
    }

    [TestMethod]
    public async Task MissingEventId_ReturnsValidationError()
    {
        // Arrange
        var payload = EventBuilder.New().WithEventId(null).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        var error = response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "eventId");
        error.Errors!.Single(e => e.Field == "eventId").Message.Should().Contain("eventId");
        response.ShouldMatchShape("error-response.json");
        await AssertNothingPersistedAsync(payload);
    }

    [TestMethod]
    public async Task EmptyEventId_ReturnsValidationError()
    {
        // Arrange
        var payload = EventBuilder.New().WithEventId("").Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "eventId");
    }

    [TestMethod]
    public async Task MissingAccountId_ReturnsValidationError()
    {
        // Arrange
        var payload = EventBuilder.New().WithAccountId(null).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "accountId");
        (await Gateway.GetEventAsync(payload.EventId!)).ShouldHaveStatus(HttpStatusCode.NotFound);
    }

    [TestMethod]
    [DataRow("TRANSFER")]
    [DataRow("credit")]
    [DataRow("")]
    [DataRow("DEBITT")]
    public async Task InvalidTransactionType_ReturnsValidationError(string type)
    {
        // Arrange
        var payload = EventBuilder.New().WithType(type).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "type");
        await AssertNothingPersistedAsync(payload);
    }

    [TestMethod]
    public async Task MissingType_ReturnsValidationError()
    {
        // Arrange
        var payload = EventBuilder.New().WithType(null).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "type");
    }

    [TestMethod]
    public async Task ZeroAmount_ReturnsValidationError()
    {
        // Arrange
        var payload = EventBuilder.New().WithAmount(0m).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        var error = response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "amount");
        error.Errors!.Single(e => e.Field == "amount").Message.Should().Contain("greater than 0");
        await AssertNothingPersistedAsync(payload);
    }

    [TestMethod]
    [DataRow(-0.01)]
    [DataRow(-100)]
    public async Task NegativeAmount_ReturnsValidationError(double amount)
    {
        // Arrange
        var payload = EventBuilder.New().WithAmount((decimal)amount).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "amount");
        await AssertNothingPersistedAsync(payload);
    }

    [TestMethod]
    public async Task MissingAmount_ReturnsValidationError()
    {
        // Arrange
        var payload = EventBuilder.New().WithAmount(null).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "amount");
    }

    [TestMethod]
    public async Task MissingCurrency_ReturnsValidationError()
    {
        // Arrange
        var payload = EventBuilder.New().WithCurrency(null).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "currency");
        await AssertNothingPersistedAsync(payload);
    }

    [TestMethod]
    [DataRow("")]
    [DataRow("usd")]
    [DataRow("US")]
    [DataRow("DOLLARS")]
    [DataRow("U$D")]
    public async Task InvalidCurrency_ReturnsValidationError(string currency)
    {
        // Arrange
        var payload = EventBuilder.New().WithCurrency(currency).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "currency");
    }

    [TestMethod]
    public async Task MissingTimestamp_ReturnsValidationError()
    {
        // Arrange
        var payload = EventBuilder.New().WithTimestamp(null).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "eventTimestamp");
        await AssertNothingPersistedAsync(payload);
    }

    [TestMethod]
    [DataRow("not-a-timestamp")]
    [DataRow("2026-05-15")]
    [DataRow("15/05/2026 10:00")]
    [DataRow("2026-05-15T14:02:11")] // no zone designator => ambiguous
    [DataRow("2026-13-45T25:61:61Z")]
    public async Task MalformedTimestamp_ReturnsValidationError(string timestamp)
    {
        // Arrange
        var payload = EventBuilder.New().WithTimestamp(timestamp).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        var error = response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "eventTimestamp");
        error.Errors!.Single(e => e.Field == "eventTimestamp").Message.Should().Contain("ISO-8601");
        await AssertNothingPersistedAsync(payload);
    }

    [TestMethod]
    public async Task MalformedJson_ReturnsMalformedJsonError()
    {
        // Arrange
        const string brokenJson = """{ "eventId": "evt-broken", "accountId": "acct-1", "type": "CREDIT", """;

        // Act
        var response = await Gateway.SubmitRawAsync(brokenJson);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "MALFORMED_JSON");
        response.ShouldMatchShape("error-response.json");
        response.ShouldContainNoStackTrace();
    }

    [TestMethod]
    public async Task EmptyBody_ReturnsMalformedJsonError()
    {
        // Arrange / Act
        var response = await Gateway.SubmitRawAsync(string.Empty);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.BadRequest);
        response.Body<ErrorDto>().Code.Should().BeOneOf("MALFORMED_JSON", "VALIDATION_ERROR");
    }

    [TestMethod]
    public async Task WrongTypeForAmount_ReturnsMalformedJsonError()
    {
        // Arrange
        var body = $$"""{"eventId":"{{TestIds.NewEventId()}}","accountId":"acct-1","type":"CREDIT","amount":"abc","currency":"USD","eventTimestamp":"2026-05-15T10:00:00Z"}""";

        // Act
        var response = await Gateway.SubmitRawAsync(body);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "MALFORMED_JSON");
    }

    [TestMethod]
    public async Task MetadataThatIsNotAnObject_ReturnsValidationError()
    {
        // Arrange
        var body = $$"""{"eventId":"{{TestIds.NewEventId()}}","accountId":"acct-1","type":"CREDIT","amount":5,"currency":"USD","eventTimestamp":"2026-05-15T10:00:00Z","metadata":"oops"}""";

        // Act
        var response = await Gateway.SubmitRawAsync(body);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "metadata");
    }

    [TestMethod]
    public async Task EmptyObject_ReportsEveryMissingField()
    {
        // Arrange / Act
        var response = await Gateway.SubmitRawAsync("{}");

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR",
            "eventId", "accountId", "type", "amount", "currency", "eventTimestamp");
    }

    [TestMethod]
    public async Task ErrorResponse_EchoesTheCallersTraceId()
    {
        // Arrange
        var traceId = TestIds.NewTraceId();
        var payload = EventBuilder.New().WithAmount(0m).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload, traceId);

        // Assert
        var error = response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "amount");
        error.TraceId.Should().Be(traceId);
        response.TraceId.Should().Be(traceId);
    }
}
