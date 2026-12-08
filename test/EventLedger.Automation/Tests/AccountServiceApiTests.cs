using System.Net;
using EventLedger.Automation.Clients;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>Direct tests of the internal Account Service API (functional + negative).</summary>
[TestClass]
[TestCategory("AccountService")]
public class AccountServiceApiTests : ApiTestBase
{
    [TestMethod]
    public async Task ApplyCredit_CreatesAccountAndReturnsBalance()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();

        // Act
        var response = await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(150m));

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created);
        var body = response.Body<TransactionDto>();
        body.AccountId.Should().Be(accountId);
        body.Balance.Should().Be(150m);
        body.Duplicate.Should().BeFalse();
    }

    [TestMethod]
    public async Task ApplyDebit_ReducesBalance()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(100m));

        // Act
        var response = await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Debit(35m));

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created).Body<TransactionDto>().Balance.Should().Be(65m);
    }

    [TestMethod]
    public async Task DecimalArithmetic_IsExact()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(0.1m));

        // Act
        await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(0.2m));

        // Assert
        (await Accounts.GetBalanceAsync(accountId)).Body<BalanceDto>().Balance.Should().Be(0.3m);
    }

    [TestMethod]
    public async Task GetAccount_ReturnsCurrencyCountAndTimestamps()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(10m, timestamp: "2026-05-15T10:00:00Z"));
        await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(10m, timestamp: "2026-05-15T09:00:00Z"));

        // Act
        var account = (await Accounts.GetAccountAsync(accountId)).Body<AccountDto>();

        // Assert
        account.Currency.Should().Be("USD");
        account.TransactionCount.Should().Be(2);
        account.Balance.Should().Be(20m);
        account.LastEventTimestamp.Should().Be("2026-05-15T10:00:00Z", "lastEventTimestamp is the latest event time, not the latest arrival");
    }

    [TestMethod]
    public async Task UnknownAccount_ReturnsNotFoundForBalanceAndInfo()
    {
        // Arrange
        var accountId = TestIds.NewAccountId("ghost");

        // Act
        var balance = await Accounts.GetBalanceAsync(accountId);
        var info = await Accounts.GetAccountAsync(accountId);

        // Assert
        balance.ShouldBeError(HttpStatusCode.NotFound, "ACCOUNT_NOT_FOUND");
        info.ShouldBeError(HttpStatusCode.NotFound, "ACCOUNT_NOT_FOUND");
    }

    [TestMethod]
    public async Task CurrencyMismatch_IsRejectedWith422AndBalanceUnchanged()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(100m, currency: "USD"));

        // Act
        var response = await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(5m, currency: "EUR"));

        // Assert
        response.ShouldBeError(HttpStatusCode.UnprocessableEntity, "CURRENCY_MISMATCH");
        (await Accounts.GetBalanceAsync(accountId)).Body<BalanceDto>().Balance.Should().Be(100m);
    }

    [TestMethod]
    public async Task SameEventIdWithDifferentAmount_ReturnsConflict()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        var original = TransactionPayload.Credit(100m);
        await Accounts.ApplyTransactionAsync(accountId, original);

        // Act
        var response = await Accounts.ApplyTransactionAsync(accountId, TransactionPayload.Credit(200m, eventId: original.EventId));

        // Assert
        response.ShouldBeError(HttpStatusCode.Conflict, "EVENT_CONFLICT");
    }

    [TestMethod]
    public async Task MissingFields_AreReportedIndividually()
    {
        // Arrange / Act
        var response = await Accounts.ApplyRawAsync(TestIds.NewAccountId(), "{}");

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "eventId", "type", "amount", "currency", "eventTimestamp");
    }

    [TestMethod]
    [DataRow("DEPOSIT", 10, "USD", "2026-05-15T10:00:00Z", "type")]
    [DataRow("CREDIT", 0, "USD", "2026-05-15T10:00:00Z", "amount")]
    [DataRow("CREDIT", -5, "USD", "2026-05-15T10:00:00Z", "amount")]
    [DataRow("CREDIT", 10, "usd", "2026-05-15T10:00:00Z", "currency")]
    [DataRow("CREDIT", 10, "USD", "yesterday", "eventTimestamp")]
    public async Task InvalidValues_ReturnValidationErrors(string type, int amount, string currency, string timestamp, string field)
    {
        // Arrange
        var tx = new TransactionPayload { EventId = TestIds.NewEventId(), Type = type, Amount = amount, Currency = currency, EventTimestamp = timestamp };

        // Act
        var response = await Accounts.ApplyTransactionAsync(TestIds.NewAccountId(), tx);

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", field);
    }

    [TestMethod]
    public async Task MalformedJson_ReturnsMalformedJsonError()
    {
        // Arrange / Act
        var response = await Accounts.ApplyRawAsync(TestIds.NewAccountId(), "{ \"eventId\": ");

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "MALFORMED_JSON");
    }

    [TestMethod]
    public async Task RejectedTransaction_DoesNotCreateTheAccount()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();

        // Act
        await Accounts.ApplyTransactionAsync(accountId, new TransactionPayload { EventId = "x", Type = "CREDIT", Amount = -1, Currency = "USD", EventTimestamp = "2026-05-15T10:00:00Z" });

        // Assert
        (await Accounts.GetAccountAsync(accountId)).ShouldHaveStatus(HttpStatusCode.NotFound);
    }
}
