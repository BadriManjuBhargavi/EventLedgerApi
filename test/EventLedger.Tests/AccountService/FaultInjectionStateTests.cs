using EventLedger.AccountService.Testing;
using FluentAssertions;

namespace EventLedger.Tests.AccountService;

[TestClass]
public class FaultInjectionStateTests
{
    private static FaultRule Rule(string account, int? status = 503, int remaining = -1, string operation = "any") =>
        new() { AccountId = account, StatusCode = status, Remaining = remaining, Operation = operation };

    [TestMethod]
    public void TryConsume_NoRule_ReturnsNull()
    {
        // Arrange
        var state = new FaultInjectionState();

        // Act
        var rule = state.TryConsume("acct-1", "transactions");

        // Assert
        rule.Should().BeNull();
    }

    [TestMethod]
    public void TryConsume_UnlimitedRule_AppliesEveryTimeUntilCleared()
    {
        // Arrange
        var state = new FaultInjectionState();
        state.Set(Rule("acct-1"));

        // Act / Assert
        for (var i = 0; i < 5; i++) state.TryConsume("acct-1", "transactions").Should().NotBeNull();
        state.Clear("acct-1");
        state.TryConsume("acct-1", "transactions").Should().BeNull();
    }

    [TestMethod]
    public void TryConsume_LimitedRule_ExpiresAfterRemainingUses()
    {
        // Arrange
        var state = new FaultInjectionState();
        state.Set(Rule("acct-1", remaining: 2));

        // Act
        var results = Enumerable.Range(0, 4).Select(_ => state.TryConsume("acct-1", "transactions")).ToList();

        // Assert - two faulty calls, then the service behaves normally again (recovery)
        results.Select(r => r is not null).Should().Equal(true, true, false, false);
    }

    [TestMethod]
    public void TryConsume_IsScopedToTheAccount()
    {
        // Arrange
        var state = new FaultInjectionState();
        state.Set(Rule("acct-faulty"));

        // Act / Assert
        state.TryConsume("acct-healthy", "transactions").Should().BeNull();
        state.TryConsume("acct-faulty", "transactions").Should().NotBeNull();
    }

    [TestMethod]
    public void TryConsume_OperationScopedRule_OnlyMatchesThatOperation()
    {
        // Arrange
        var state = new FaultInjectionState();
        state.Set(Rule("acct-1", operation: "balance"));

        // Act / Assert
        state.TryConsume("acct-1", "transactions").Should().BeNull();
        state.TryConsume("acct-1", "balance").Should().NotBeNull();
    }

    [TestMethod]
    public void Journal_RecordsAndFiltersByAccount()
    {
        // Arrange
        var state = new FaultInjectionState();
        RecordedRequest Req(string account) => new("t", "POST", $"/accounts/{account}/transactions", account, "transactions", new(), null, null);

        // Act
        state.Record(Req("a"));
        state.Record(Req("b"));
        state.Record(Req("a"));

        // Assert
        state.Query("a").Should().HaveCount(2);
        state.Query("b").Should().HaveCount(1);
        state.Query(null).Should().HaveCount(3);
    }
}
