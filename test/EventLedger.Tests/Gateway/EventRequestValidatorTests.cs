using System.Text.Json;
using EventLedger.Gateway.Models;
using FluentAssertions;

namespace EventLedger.Tests.Gateway;

[TestClass]
public class EventRequestValidatorTests
{
    private static EventRequest ValidRequest() => new()
    {
        EventId = "evt-001",
        AccountId = "acct-123",
        Type = "CREDIT",
        Amount = 150.00m,
        Currency = "USD",
        EventTimestamp = "2026-05-15T14:02:11Z"
    };

    [TestMethod]
    public void Validate_ValidRequest_ReturnsNormalisedEvent()
    {
        // Arrange
        var request = ValidRequest();

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.IsValid.Should().BeTrue();
        result.Event!.EventTimestamp.UtcDateTime.Should().Be(new DateTime(2026, 5, 15, 14, 2, 11, DateTimeKind.Utc));
    }

    [TestMethod]
    public void Validate_EventIdMissing_ReportsEventIdError()
    {
        // Arrange
        var request = ValidRequest();
        request.EventId = null;

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle(e => e.Field == "eventId");
    }

    [TestMethod]
    public void Validate_AccountIdBlank_ReportsAccountIdError()
    {
        // Arrange
        var request = ValidRequest();
        request.AccountId = "   ";

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.Errors.Should().ContainSingle(e => e.Field == "accountId");
    }

    [TestMethod]
    [DataRow("TRANSFER")]
    [DataRow("credit")]
    [DataRow("")]
    public void Validate_InvalidType_ReportsTypeError(string type)
    {
        // Arrange
        var request = ValidRequest();
        request.Type = type;

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.Errors.Should().ContainSingle(e => e.Field == "type");
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(-5)]
    public void Validate_NonPositiveAmount_ReportsAmountError(int amount)
    {
        // Arrange
        var request = ValidRequest();
        request.Amount = amount;

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.Errors.Should().ContainSingle(e => e.Field == "amount" && e.Message.Contains("greater than 0"));
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("")]
    [DataRow("usd")]
    [DataRow("US")]
    public void Validate_InvalidCurrency_ReportsCurrencyError(string? currency)
    {
        // Arrange
        var request = ValidRequest();
        request.Currency = currency;

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.Errors.Should().ContainSingle(e => e.Field == "currency");
    }

    [TestMethod]
    [DataRow(null)]
    [DataRow("not-a-timestamp")]
    [DataRow("2026-05-15")]
    [DataRow("2026-05-15T14:02:11")] // no offset => ambiguous => rejected
    [DataRow("2026-13-45T25:61:61Z")]
    public void Validate_BadTimestamp_ReportsTimestampError(string? timestamp)
    {
        // Arrange
        var request = ValidRequest();
        request.EventTimestamp = timestamp;

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.Errors.Should().ContainSingle(e => e.Field == "eventTimestamp");
    }

    [TestMethod]
    [DataRow("2026-05-15T14:02:11Z")]
    [DataRow("2026-05-15T14:02:11.123Z")]
    [DataRow("2026-05-15T16:02:11+02:00")]
    public void Validate_AcceptedTimestampFormats_AreValid(string timestamp)
    {
        // Arrange
        var request = ValidRequest();
        request.EventTimestamp = timestamp;

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.IsValid.Should().BeTrue(because: string.Join(";", result.Errors.Select(e => e.Message)));
    }

    [TestMethod]
    public void Validate_MetadataNotAnObject_ReportsMetadataError()
    {
        // Arrange
        var request = ValidRequest();
        request.Metadata = JsonDocument.Parse("\"just-a-string\"").RootElement;

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.Errors.Should().ContainSingle(e => e.Field == "metadata");
    }

    [TestMethod]
    public void Validate_EmptyPayload_ReportsEveryRequiredField()
    {
        // Arrange
        var request = new EventRequest();

        // Act
        var result = EventRequestValidator.Validate(request);

        // Assert
        result.Errors.Select(e => e.Field).Should()
            .BeEquivalentTo("eventId", "accountId", "type", "amount", "currency", "eventTimestamp");
    }
}
