using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;
using EventLedger.Automation.TestData;
using FluentAssertions;

namespace EventLedger.Automation.Tests;

[TestClass]
[TestCategory("OutOfOrder")]
public class OutOfOrderTests : ApiTestBase
{
    [TestMethod]
    public async Task ThreeEventsSubmittedOutOfOrder_AreListedChronologicallyWithBalance130()
    {
        // Arrange - arrival order: 10:05 +100, 10:03 -20, 10:04 +50
        var accountId = TestIds.NewAccountId();
        var e1005 = EventBuilder.New(accountId).Credit(100m).AtMinute(5).Build();
        var e1003 = EventBuilder.New(accountId).Debit(20m).AtMinute(3).Build();
        var e1004 = EventBuilder.New(accountId).Credit(50m).AtMinute(4).Build();

        // Act
        foreach (var p in new[] { e1005, e1003, e1004 }) await SubmitExpectingCreatedAsync(p);
        var events = await GetEventsAsync(accountId);

        // Assert - ordering by eventTimestamp, NOT arrival
        events.Select(e => e.EventId).Should().Equal(e1003.EventId, e1004.EventId, e1005.EventId);
        events.Select(e => e.EventTimestamp).Should().BeInAscendingOrder();
        // Assert - final balance: -20 + 50 + 100 = 130
        await AssertBalanceAsync(accountId, 130m);
    }

    [TestMethod]
    public async Task FourShuffledEvents_AreReturnedInTimestampOrder()
    {
        // Arrange - submit order evt-103(10:05), evt-101(10:01), evt-104(10:07), evt-102(10:03)
        var accountId = TestIds.NewAccountId();
        var evt101 = EventBuilder.New(accountId).Credit(10m).AtMinute(1).Build();
        var evt102 = EventBuilder.New(accountId).Debit(4m).AtMinute(3).Build();
        var evt103 = EventBuilder.New(accountId).Credit(25m).AtMinute(5).Build();
        var evt104 = EventBuilder.New(accountId).Credit(1.5m).AtMinute(7).Build();
        var submittedInOrder = new[] { evt103, evt101, evt104, evt102 };

        // Act
        foreach (var p in submittedInOrder) await SubmitExpectingCreatedAsync(p);
        var events = await GetEventsAsync(accountId);

        // Assert
        events.Select(e => e.EventId).Should().Equal(evt101.EventId, evt102.EventId, evt103.EventId, evt104.EventId);
        await AssertBalanceAsync(accountId, submittedInOrder.Sum(EventBuilder.SignedAmount));
    }

    [TestMethod]
    public async Task EventsWithDifferentUtcOffsets_AreOrderedByInstantNotByText()
    {
        // Arrange - 10:30+02:00 (= 08:30Z) is EARLIER than 09:00Z even though its text sorts later
        var accountId = TestIds.NewAccountId();
        var later = EventBuilder.New(accountId).Credit(1m).WithTimestamp("2026-05-15T09:00:00Z").Build();
        var earlier = EventBuilder.New(accountId).Credit(2m).WithTimestamp("2026-05-15T10:30:00+02:00").Build();

        // Act
        await SubmitExpectingCreatedAsync(later);
        await SubmitExpectingCreatedAsync(earlier);
        var events = await GetEventsAsync(accountId);

        // Assert
        events.Select(e => e.EventId).Should().Equal(earlier.EventId, later.EventId);
        events[0].EventTimestamp.Should().Be("2026-05-15T08:30:00Z");
    }

    [TestMethod]
    public async Task EventsWithIdenticalTimestamps_AreReturnedInAStableOrder()
    {
        // Arrange
        var accountId = TestIds.NewAccountId();
        var payloads = Enumerable.Range(0, 4).Select(_ => EventBuilder.New(accountId).Credit(5m).AtMinute(9).Build()).ToList();
        foreach (var p in payloads) await SubmitExpectingCreatedAsync(p);

        // Act
        var first = (await GetEventsAsync(accountId)).Select(e => e.EventId).ToList();
        var second = (await GetEventsAsync(accountId)).Select(e => e.EventId).ToList();

        // Assert
        first.Should().HaveCount(4);
        second.Should().Equal(first, "ties must not reshuffle between calls");
    }

    [TestMethod]
    public async Task BalanceIsIndependentOfArrivalOrder()
    {
        // Arrange - same four transactions, two accounts, opposite arrival order
        var forward = TestIds.NewAccountId();
        var backward = TestIds.NewAccountId();
        decimal[] amounts = [100m, -30m, 45.5m, -12.25m];
        var forwardEvents = amounts.Select((a, i) => (a > 0 ? EventBuilder.New(forward).Credit(a) : EventBuilder.New(forward).Debit(-a)).AtMinute(i).Build()).ToList();
        var backwardEvents = amounts.Select((a, i) => (a > 0 ? EventBuilder.New(backward).Credit(a) : EventBuilder.New(backward).Debit(-a)).AtMinute(i).Build()).ToList();

        // Act
        foreach (var p in forwardEvents) await SubmitExpectingCreatedAsync(p);
        foreach (var p in Enumerable.Reverse(backwardEvents)) await SubmitExpectingCreatedAsync(p);

        // Assert
        var expected = amounts.Sum();
        await AssertBalanceAsync(forward, expected);
        await AssertBalanceAsync(backward, expected);
        (await GetEventsAsync(backward)).Select(e => e.EventId).Should().Equal(backwardEvents.Select(e => e.EventId));
    }
}
