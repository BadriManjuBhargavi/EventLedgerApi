using System.Net;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

[TestClass]
[TestCategory("Functional")]
public class FunctionalTests : ApiTestBase
{
    [TestMethod]
    public async Task CreateCreditEvent_ReturnsCreatedAndAppliedEvent()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(150.00m).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created).ShouldMatchShape("event-response.json");
        var body = response.Body<EventDto>();
        body.EventId.Should().Be(payload.EventId);
        body.AccountId.Should().Be(payload.AccountId);
        body.Type.Should().Be("CREDIT");
        body.Amount.Should().Be(150.00m);
        body.Currency.Should().Be("USD");
        body.EventTimestamp.Should().Be(payload.EventTimestamp);
        body.Status.Should().Be("APPLIED");
        response.Header("Location").Should().EndWith($"/events/{payload.EventId}");
    }

    [TestMethod]
    public async Task CreateDebitEvent_ReturnsCreatedAndAppliedEvent()
    {
        // Arrange
        var payload = EventBuilder.New().Debit(40m).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created);
        var body = response.Body<EventDto>();
        body.Type.Should().Be("DEBIT");
        body.Status.Should().Be("APPLIED");
    }

    [TestMethod]
    public async Task GetEventById_ReturnsTheStoredEvent()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(75.25m).Build();
        await SubmitExpectingCreatedAsync(payload);

        // Act
        var response = await Gateway.GetEventAsync(payload.EventId!);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("event-response.json");
        var body = response.Body<EventDto>();
        body.EventId.Should().Be(payload.EventId);
        body.Amount.Should().Be(75.25m);
        body.Metadata.Should().NotBeNull();
        body.Metadata!.Value.GetProperty("source").GetString().Should().Be("automation");
        body.Metadata!.Value.GetProperty("batchId").GetString().Should().Be("B-9042");
    }

    [TestMethod]
    public async Task GetEventById_Unknown_ReturnsNotFoundWithErrorBody()
    {
        // Arrange
        var unknownId = TestIds.NewEventId("missing");

        // Act
        var response = await Gateway.GetEventAsync(unknownId);

        // Assert
        response.ShouldBeError(HttpStatusCode.NotFound, "EVENT_NOT_FOUND").Message.Should().Contain(unknownId);
        response.ShouldMatchShape("error-response.json");
    }

    [TestMethod]
    public async Task GetEventsByAccount_ReturnsOnlyThatAccountsEvents()
    {
        // Arrange
        var accountA = TestIds.NewAccountId();
        var accountB = TestIds.NewAccountId();
        var a1 = EventBuilder.New(accountA).Credit(10m).AtMinute(1).Build();
        var a2 = EventBuilder.New(accountA).Credit(20m).AtMinute(2).Build();
        var b1 = EventBuilder.New(accountB).Credit(30m).AtMinute(1).Build();
        foreach (var p in new[] { a1, a2, b1 }) await SubmitExpectingCreatedAsync(p);

        // Act
        var events = await GetEventsAsync(accountA);

        // Assert
        events.Select(e => e.EventId).Should().Equal(a1.EventId, a2.EventId);
        events.Should().OnlyContain(e => e.AccountId == accountA);
    }

    [TestMethod]
    public async Task GetEventsByAccount_UnknownAccount_ReturnsEmptyList()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();

        // Act
        var events = await GetEventsAsync(accountId);

        // Assert
        events.Should().BeEmpty();
    }

    [TestMethod]
    public async Task GetEventsByAccount_MissingAccountParameter_ReturnsValidationError()
    {
        // Arrange / Act
        var response = await Gateway.GetEventsWithoutAccountAsync();

        // Assert
        response.ShouldBeError(HttpStatusCode.BadRequest, "VALIDATION_ERROR", "account");
    }

    [TestMethod]
    public async Task Balance_AfterCreditsAndDebits_EqualsSignedSum()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        var payloads = new[]
        {
            EventBuilder.New(accountId).Credit(200m).AtMinute(1).Build(),
            EventBuilder.New(accountId).Debit(50.50m).AtMinute(2).Build(),
            EventBuilder.New(accountId).Credit(0.25m).AtMinute(3).Build()
        };
        foreach (var p in payloads) await SubmitExpectingCreatedAsync(p);

        // Act
        var response = await Gateway.GetBalanceAsync(accountId);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("balance-response.json");
        var balance = response.Body<BalanceDto>();
        balance.Balance.Should().Be(payloads.Sum(EventBuilder.SignedAmount));
        balance.Currency.Should().Be("USD");
        balance.TransactionCount.Should().Be(3);
    }

    [TestMethod]
    public async Task Balance_UnknownAccount_ReturnsNotFound()
    {
        // Arrange
        var accountId = TestIds.NewAccountId("ghost");

        // Act
        var response = await Gateway.GetBalanceAsync(accountId);

        // Assert
        response.ShouldBeError(HttpStatusCode.NotFound, "ACCOUNT_NOT_FOUND");
    }

    [TestMethod]
    public async Task DebitLargerThanBalance_IsAcceptedAndBalanceGoesNegative()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        await SubmitExpectingCreatedAsync(EventBuilder.New(accountId).Credit(10m).AtMinute(1).Build());

        // Act
        await SubmitExpectingCreatedAsync(EventBuilder.New(accountId).Debit(25m).AtMinute(2).Build());

        // Assert
        await AssertBalanceAsync(accountId, -15m);
    }

    [TestMethod]
    public async Task EventWithoutMetadata_IsAccepted()
    {
        // Arrange
        var payload = EventBuilder.New().WithoutMetadata().Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created);
        response.Body<EventDto>().Metadata.Should().BeNull();
    }

    [TestMethod]
    public async Task EventTimestampWithOffset_IsNormalisedToUtc()
    {
        // Arrange
        var payload = EventBuilder.New().WithTimestamp("2026-05-15T16:02:11+02:00").Build();

        // Act
        var response = await Gateway.SubmitEventAsync(payload);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.Created);
        response.Body<EventDto>().EventTimestamp.Should().Be("2026-05-15T14:02:11Z");
    }

    [TestMethod]
    public async Task CurrencyDifferentFromAccountCurrency_IsRejectedWithUnprocessableEntity()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        await SubmitExpectingCreatedAsync(EventBuilder.New(accountId).WithCurrency("USD").Build());
        var eurEvent = EventBuilder.New(accountId).WithCurrency("EUR").Build();

        // Act
        var response = await Gateway.SubmitEventAsync(eurEvent);

        // Assert
        response.ShouldBeError(HttpStatusCode.UnprocessableEntity, "TRANSACTION_REJECTED");
        await AssertBalanceAsync(accountId, 100m);
        (await Gateway.GetEventsByAccountAsync(accountId)).Body<List<EventDto>>().Should().HaveCount(1);
    }

    [TestMethod]
    public async Task UnknownRoute_ReturnsNotFound()
    {
        // Arrange / Act
        var response = await Gateway.GetEventAsync("a/b/c");

        // Assert
        response.StatusCode.Should().BeOneOf(HttpStatusCode.NotFound, HttpStatusCode.BadRequest);
    }
}
