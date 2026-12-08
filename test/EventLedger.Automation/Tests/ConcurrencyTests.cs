using System.Net;
using EventLedger.Automation.Clients;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>
/// Race-condition scenarios. Why these tests are not flaky:
///  1. Fresh unique eventId/accountId per test - no interference from other tests or earlier runs.
///  2. A start gate (ConcurrentRunner) releases all clients together once every one is ready - no Task.Delay guessing.
///  3. Assertions are on INVARIANTS (exactly one 201, one stored event, balance changed once), never on which client won,
///     response order or timing.
///  4. State is verified after all responses have returned, via the API, with no polling needed because the Gateway
///     commits before it responds.
///  5. The scenario is repeated several rounds to raise the chance of exposing a race while staying deterministic in outcome.
/// </summary>
[TestClass]
[TestCategory("Concurrency")]
public class ConcurrencyTests : ApiTestBase
{
    private IReadOnlyList<Func<Task<ApiResponse>>> Clients(EventPayload payload, int count) =>
        Enumerable.Range(0, count).Select(_ => (Func<Task<ApiResponse>>)(() => Gateway.SubmitEventAsync(payload))).ToList();

    [TestMethod]
    public async Task FiveClientsSubmittingTheSameEvent_RecordOneLogicalTransaction()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(100m).Build();

        // Act
        var responses = await ConcurrentRunner.RunSimultaneouslyAsync(Clients(payload, 5));

        // Assert - responses are acceptable and deterministic
        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created || r.StatusCode == HttpStatusCode.OK,
            "no client may see a 5xx or a conflict: {0}", string.Join(" | ", responses.Select(r => r.Describe())));
        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1, "exactly one client wins the race");
        responses.Select(r => r.Body<EventDto>().EventId).Distinct().Should().ContainSingle().Which.Should().Be(payload.EventId);
        responses.Select(r => r.Body<EventDto>().ReceivedAt).Distinct().Should().HaveCount(1, "everyone sees the same stored event");

        // Assert - state
        (await GetEventsAsync(payload.AccountId!)).Should().HaveCount(1);
        await AssertBalanceAsync(payload.AccountId!, 100m);
        (await Accounts.GetAccountAsync(payload.AccountId!)).Body<AccountDto>().TransactionCount.Should().Be(1);
    }

    [TestMethod]
    public async Task TwentyClientsSubmittingTheSameEvent_NeverDuplicate()
    {
        // Arrange
        var payload = EventBuilder.New().Credit(250m).Build();

        // Act
        var responses = await ConcurrentRunner.RunSimultaneouslyAsync(Clients(payload, 20));

        // Assert
        responses.Should().OnlyContain(r => (int)r.StatusCode == 200 || (int)r.StatusCode == 201);
        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        await AssertBalanceAsync(payload.AccountId!, 250m);
        (await GetEventsAsync(payload.AccountId!)).Should().HaveCount(1);
    }

    [TestMethod]
    public async Task RepeatedRounds_EachEventIsAppliedExactlyOnce()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        const int rounds = 5;
        const decimal amount = 10m;

        // Act
        for (var round = 0; round < rounds; round++)
        {
            var payload = EventBuilder.New(accountId).Credit(amount).AtMinute(round).Build();
            var responses = await ConcurrentRunner.RunSimultaneouslyAsync(Clients(payload, 8));
            responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1, "round {0}", round);
        }

        // Assert
        await AssertBalanceAsync(accountId, rounds * amount);
        (await GetEventsAsync(accountId)).Should().HaveCount(rounds);
    }

    [TestMethod]
    public async Task ConcurrentDistinctEventsOnOneAccount_LoseNoUpdates()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        var payloads = Enumerable.Range(0, 25)
            .Select(i => EventBuilder.New(accountId).Credit(i + 1).AtMinute(i).Build()).ToList();
        var calls = payloads.Select(p => (Func<Task<ApiResponse>>)(() => Gateway.SubmitEventAsync(p))).ToList();

        // Act
        var responses = await ConcurrentRunner.RunSimultaneouslyAsync(calls);

        // Assert
        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created, string.Join(" | ", responses.Where(r => r.StatusCode != HttpStatusCode.Created).Select(r => r.Describe())));
        await AssertBalanceAsync(accountId, payloads.Sum(EventBuilder.SignedAmount));
        var events = await GetEventsAsync(accountId);
        events.Should().HaveCount(payloads.Count);
        events.Select(e => e.EventTimestamp).Should().BeInAscendingOrder();
    }

    [TestMethod]
    public async Task MixOfDuplicatesAndNewEvents_EachLogicalEventAppliedOnce()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        var payloads = Enumerable.Range(0, 5).Select(i => EventBuilder.New(accountId).Credit(100).AtMinute(i).Build()).ToList();
        var calls = payloads.SelectMany(p => Enumerable.Range(0, 4).Select(_ => (Func<Task<ApiResponse>>)(() => Gateway.SubmitEventAsync(p)))).ToList();

        // Act
        var responses = await ConcurrentRunner.RunSimultaneouslyAsync(calls);

        // Assert
        responses.Should().OnlyContain(r => (int)r.StatusCode == 200 || (int)r.StatusCode == 201);
        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(5);
        await AssertBalanceAsync(accountId, 500m);
        (await GetEventsAsync(accountId)).Should().HaveCount(5);
    }

    [TestMethod]
    public async Task ConcurrentDuplicatesDirectlyAtAccountService_ApplyOnce()
    {
        // Arrange (provider-level guarantee that backs the Gateway's retries)
        var accountId = TestIds.NewAccountId();
        var tx = TransactionPayload.Credit(60m);
        var calls = Enumerable.Range(0, 10)
            .Select(_ => (Func<Task<ApiResponse>>)(() => Accounts.ApplyTransactionAsync(accountId, tx))).ToList();

        // Act
        var responses = await ConcurrentRunner.RunSimultaneouslyAsync(calls);

        // Assert
        responses.Count(r => r.StatusCode == HttpStatusCode.Created).Should().Be(1);
        responses.Count(r => r.StatusCode == HttpStatusCode.OK).Should().Be(9);
        (await Accounts.GetAccountAsync(accountId)).Body<AccountDto>().Balance.Should().Be(60m);
    }
}
