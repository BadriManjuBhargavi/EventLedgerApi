using System.Net;
using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

/// <summary>
/// The REAL Account Service becomes unreachable for an account (connection dropped on every call - the same symptom
/// as a crashed or stopped service). The suite distinguishes two categories:
///   LocalQuery           - served from Gateway storage: must keep working.
///   DownstreamDependent  - needs the Account Service: must fail gracefully (fast, controlled 503), never hang or 500.
/// (To see the same behaviour with the whole container stopped: `docker compose stop account-service` - see README.)
/// </summary>
[TestClass]
[TestCategory("Degradation")]
public class GracefulDegradationTests : FaultTestBase
{
    private sealed record Seed(string AccountId, EventPayload First, EventPayload Second);

    /// <summary>Arrange helper: seed two applied events while the dependency is healthy, then take it "down".</summary>
    private async Task<Seed> SeedThenBreakAccountServiceAsync()
    {
        var accountId = TestIds.NewAccountId();
        var first = EventBuilder.New(accountId).Credit(100m).AtMinute(2).Build();
        var second = EventBuilder.New(accountId).Debit(30m).AtMinute(1).Build();
        await SubmitExpectingCreatedAsync(first);
        await SubmitExpectingCreatedAsync(second);

        await Faults.DropConnectionAsync(accountId);
        return new Seed(accountId, first, second);
    }

    [TestMethod]
    [TestCategory("LocalQuery")]
    public async Task GetEventById_StillWorksWhileAccountServiceIsDown()
    {
        // Arrange
        var seed = await SeedThenBreakAccountServiceAsync();

        // Act
        var response = await Gateway.GetEventAsync(seed.First.EventId!);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK).ShouldMatchShape("event-response.json");
        response.Body<EventDto>().Status.Should().Be("APPLIED");
    }

    [TestMethod]
    [TestCategory("LocalQuery")]
    public async Task GetEventsByAccount_StillWorksAndKeepsChronologicalOrder()
    {
        // Arrange
        var seed = await SeedThenBreakAccountServiceAsync();

        // Act
        var response = await Gateway.GetEventsByAccountAsync(seed.AccountId);

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK);
        response.Body<List<EventDto>>().Select(e => e.EventId).Should().Equal(seed.Second.EventId, seed.First.EventId);
    }

    [TestMethod]
    [TestCategory("LocalQuery")]
    public async Task UnknownEventLookup_StillAnswersNotFoundLocally()
    {
        // Arrange
        await SeedThenBreakAccountServiceAsync();

        // Act
        var response = await Gateway.GetEventAsync(TestIds.NewEventId("unknown"));

        // Assert
        response.ShouldBeError(HttpStatusCode.NotFound, "EVENT_NOT_FOUND");
    }

    [TestMethod]
    [TestCategory("LocalQuery")]
    public async Task Health_StaysHealthyWhileDegraded()
    {
        // Arrange
        await SeedThenBreakAccountServiceAsync();

        // Act
        var response = await Gateway.GetHealthAsync();

        // Assert
        response.ShouldHaveStatus(HttpStatusCode.OK);
        response.Body<HealthDto>().Status.Should().Be("Healthy");
    }

    [TestMethod]
    [TestCategory("DownstreamDependent")]
    public async Task PostEvent_FailsGracefullyWith503()
    {
        // Arrange
        var seed = await SeedThenBreakAccountServiceAsync();
        var newEvent = EventBuilder.New(seed.AccountId).Credit(5m).AtMinute(9).Build();

        // Act
        var response = await Gateway.SubmitEventAsync(newEvent);

        // Assert
        var error = response.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_UNAVAILABLE");
        error.Message.Should().Contain("Account Service");
        response.ShouldContainNoStackTrace();
        response.Elapsed.Should().BeLessThan(MaxExpectedDuration, "an unreachable dependency must not make the gateway hang");
    }

    [TestMethod]
    [TestCategory("DownstreamDependent")]
    public async Task GetBalance_FailsGracefullyWith503()
    {
        // Arrange
        var seed = await SeedThenBreakAccountServiceAsync();

        // Act
        var response = await Gateway.GetBalanceAsync(seed.AccountId);

        // Assert
        response.ShouldBeError(HttpStatusCode.ServiceUnavailable, "DOWNSTREAM_UNAVAILABLE");
        response.ShouldContainNoStackTrace();
        response.Elapsed.Should().BeLessThan(MaxExpectedDuration);
    }

    [TestMethod]
    [TestCategory("DownstreamDependent")]
    public async Task EventRejectedDuringOutage_IsNotListedButItsFailureIsVisibleById()
    {
        // Arrange
        var seed = await SeedThenBreakAccountServiceAsync();
        var lost = EventBuilder.New(seed.AccountId).Credit(500m).AtMinute(9).Build();
        await Gateway.SubmitEventAsync(lost);

        // Act
        var list = await GetEventsAsync(seed.AccountId);
        var byId = (await Gateway.GetEventAsync(lost.EventId!)).Body<EventDto>();

        // Assert
        list.Select(e => e.EventId).Should().NotContain(lost.EventId);
        byId.Status.Should().Be("FAILED");
    }

    [TestMethod]
    [TestCategory("Recovery")]
    public async Task WhenAccountServiceComesBack_DownstreamOperationsWorkAgain()
    {
        // Arrange - outage with one failed call (below the circuit threshold)
        var seed = await SeedThenBreakAccountServiceAsync();
        var event3 = EventBuilder.New(seed.AccountId).Credit(5m).AtMinute(9).Build();
        (await Gateway.SubmitEventAsync(event3)).ShouldHaveStatus(HttpStatusCode.ServiceUnavailable);

        // Act - the Account Service is reachable again
        await Faults.ClearAsync(seed.AccountId);
        var retry = await Gateway.SubmitEventAsync(event3);
        var balance = await Gateway.GetBalanceAsync(seed.AccountId);

        // Assert - real state in the real Account Service: 100 - 30 + 5
        retry.ShouldHaveStatus(HttpStatusCode.Created);
        balance.ShouldHaveStatus(HttpStatusCode.OK).Body<BalanceDto>().Balance.Should().Be(75m);
        (await GetEventsAsync(seed.AccountId)).Should().HaveCount(3);
    }
}
