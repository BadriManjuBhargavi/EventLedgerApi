using System.Net;
using EventLedger.Automation.Clients;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

[TestClass]
[TestCategory("Idempotency")]
public class IdempotencyTests : ApiTestBase
{
    [TestMethod]
    public async Task SameEventSubmittedFiveTimes_RecordsOneEventAndAppliesBalanceOnce()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(100m).Build();
        const int submissions = 5;

        // Act
        var responses = new List<ApiResponse>();
        for (var i = 0; i < submissions; i++)
        {
            responses.Add(await Gateway.SubmitEventAsync(payload));
        }

        // Assert - deterministic responses: first 201, every replay 200 with an identical body
        responses[0].ShouldHaveStatus(HttpStatusCode.Created);
        responses.Skip(1).ToList().ForEach(r =>
        {
            r.ShouldHaveStatus(HttpStatusCode.OK);
            r.Header("Idempotency-Replayed").Should().Be("true");
        });
        responses.Select(r => r.Body<EventDto>() with { Metadata = null }).Distinct().Should().HaveCount(1,
            "replays must return exactly the stored event, including receivedAt");

        // Assert - state: event count = 1, balance = 100 (not 200 / 300 / ...)
        (await GetEventsAsync(payload.AccountId!)).Should().ContainSingle(e => e.EventId == payload.EventId);
        await AssertBalanceAsync(payload.AccountId!, 100m);
        (await Accounts.GetAccountAsync(payload.AccountId!)).Body<AccountDto>().TransactionCount.Should().Be(1);
    }

    [TestMethod]
    public async Task ReplayedDebit_DoesNotChangeBalanceAgain()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        await SubmitExpectingCreatedAsync(EventBuilder.New(accountId).Credit(100m).AtMinute(1).Build());
        var debit = EventBuilder.New(accountId).Debit(30m).AtMinute(2).Build();
        await SubmitExpectingCreatedAsync(debit);

        // Act
        var replay = await Gateway.SubmitEventAsync(debit);

        // Assert
        replay.ShouldHaveStatus(HttpStatusCode.OK);
        await AssertBalanceAsync(accountId, 70m);
    }

    [TestMethod]
    public async Task SameEventIdWithDifferentAmount_ReturnsConflictAndKeepsOriginal()
    {
        // Arrange
        var original = EventBuilder.New().Credit(100m).Build();
        await SubmitExpectingCreatedAsync(original);
        var tampered = EventBuilder.New(original.AccountId).WithEventId(original.EventId).Credit(999m).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(tampered);

        // Assert
        response.ShouldBeError(HttpStatusCode.Conflict, "EVENT_ID_CONFLICT");
        await AssertBalanceAsync(original.AccountId!, 100m);
        (await Gateway.GetEventAsync(original.EventId!)).Body<EventDto>().Amount.Should().Be(100m);
    }

    [TestMethod]
    public async Task SameEventIdWithDifferentAccount_ReturnsConflict()
    {
        // Arrange
        var original = EventBuilder.New().Credit(100m).Build();
        await SubmitExpectingCreatedAsync(original);
        var otherAccount = EventBuilder.New().WithEventId(original.EventId).Credit(100m).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(otherAccount);

        // Assert
        response.ShouldBeError(HttpStatusCode.Conflict, "EVENT_ID_CONFLICT");
        (await Gateway.GetBalanceAsync(otherAccount.AccountId!)).ShouldHaveStatus(HttpStatusCode.NotFound);
    }

    [TestMethod]
    public async Task ReplayWithDifferentMetadata_IsStillAnIdempotentReplay()
    {
        // Arrange
        var original = EventBuilder.New().Credit(10m).Build();
        await SubmitExpectingCreatedAsync(original);
        var replay = EventBuilder.New(original.AccountId).WithEventId(original.EventId).Credit(10m)
            .WithTimestamp(original.EventTimestamp)
            .WithMetadata(new Dictionary<string, object?> { ["source"] = "retry" }).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(replay);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK);
        await AssertBalanceAsync(original.AccountId!, 10m);
    }

    [TestMethod]
    public async Task AccountService_AppliesTheSameTransactionOnlyOnce()
    {
        // Arrange (Account Service idempotency is what makes Gateway retries safe)
        var accountId = TestIds.NewAccountId();
        var tx = TransactionPayload.Credit(100m);

        // Act
        var first = await Accounts.ApplyTransactionAsync(accountId, tx);
        var second = await Accounts.ApplyTransactionAsync(accountId, tx);

        // Assert
        first.ShouldHaveStatus(HttpStatusCode.Created);
        second.ShouldHaveStatus(HttpStatusCode.OK);
        second.Body<TransactionDto>().Duplicate.Should().BeTrue();
        (await Accounts.GetBalanceAsync(accountId)).Body<BalanceDto>().Balance.Should().Be(100m);
    }
}
