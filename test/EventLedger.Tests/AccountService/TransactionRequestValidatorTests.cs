using EventLedger.AccountService.Models;
using FluentAssertions;

namespace EventLedger.Tests.AccountService;

[TestClass]
public class TransactionRequestValidatorTests
{
    private static ApplyTransactionRequest Valid() => new()
    {
        EventId = "evt-1", Type = "DEBIT", Amount = 10m, Currency = "USD", EventTimestamp = "2026-05-15T10:00:00Z"
    };

    [TestMethod]
    public void Validate_ValidRequest_IsValid()
    {
        // Arrange
        var request = Valid();

        // Act
        var result = TransactionRequestValidator.Validate("acct-1", request);

        // Assert
        result.IsValid.Should().BeTrue();
        result.Transaction!.SignedAmount.Should().Be(-10m);
    }

    [TestMethod]
    public void Validate_EmptyRequest_ReportsAllFields()
    {
        // Arrange
        var request = new ApplyTransactionRequest();

        // Act
        var result = TransactionRequestValidator.Validate("acct-1", request);

        // Assert
        result.Errors.Select(e => e.Field).Should().BeEquivalentTo("eventId", "type", "amount", "currency", "eventTimestamp");
    }

    [TestMethod]
    public void Validate_ZeroAmount_IsRejected()
    {
        // Arrange
        var request = Valid();
        request.Amount = 0;

        // Act
        var result = TransactionRequestValidator.Validate("acct-1", request);

        // Assert
        result.Errors.Should().ContainSingle(e => e.Field == "amount");
    }
}
