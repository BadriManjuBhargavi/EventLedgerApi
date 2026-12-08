using EventLedger.Gateway.Resilience;
using EventLedger.Tests.Common;
using FluentAssertions;

namespace EventLedger.Tests.Gateway;

[TestClass]
public class CircuitBreakerTests
{
    private static (CircuitBreaker Breaker, ManualTimeProvider Time) Create(int threshold = 3, int breakMs = 1000)
    {
        var time = new ManualTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        return (new CircuitBreaker(threshold, TimeSpan.FromMilliseconds(breakMs), time), time);
    }

    [TestMethod]
    public void RecordFailure_BelowThreshold_StaysClosed()
    {
        // Arrange
        var (breaker, _) = Create(threshold: 3);

        // Act
        breaker.RecordFailure();
        breaker.RecordFailure();

        // Assert
        breaker.State.Should().Be(CircuitState.Closed);
        breaker.TryAcquire().Should().BeTrue();
    }

    [TestMethod]
    public void RecordFailure_AtThreshold_OpensAndRejectsCalls()
    {
        // Arrange
        var (breaker, _) = Create(threshold: 3);

        // Act
        for (var i = 0; i < 3; i++) breaker.RecordFailure();

        // Assert
        breaker.State.Should().Be(CircuitState.Open);
        breaker.TryAcquire().Should().BeFalse();
    }

    [TestMethod]
    public void TryAcquire_AfterBreakDuration_AdmitsSingleProbe()
    {
        // Arrange
        var (breaker, time) = Create(threshold: 1, breakMs: 1000);
        breaker.RecordFailure();
        time.Advance(TimeSpan.FromMilliseconds(1001));

        // Act
        var first = breaker.TryAcquire();
        var second = breaker.TryAcquire();

        // Assert
        first.Should().BeTrue();
        second.Should().BeFalse(because: "only one probe may be in flight while half-open");
        breaker.State.Should().Be(CircuitState.HalfOpen);
    }

    [TestMethod]
    public void RecordSuccess_WhileHalfOpen_ClosesCircuit()
    {
        // Arrange
        var (breaker, time) = Create(threshold: 1, breakMs: 1000);
        breaker.RecordFailure();
        time.Advance(TimeSpan.FromMilliseconds(1001));
        breaker.TryAcquire();

        // Act
        breaker.RecordSuccess();

        // Assert
        breaker.State.Should().Be(CircuitState.Closed);
        breaker.TryAcquire().Should().BeTrue();
    }

    [TestMethod]
    public void RecordFailure_WhileHalfOpen_ReopensCircuit()
    {
        // Arrange
        var (breaker, time) = Create(threshold: 1, breakMs: 1000);
        breaker.RecordFailure();
        time.Advance(TimeSpan.FromMilliseconds(1001));
        breaker.TryAcquire();

        // Act
        breaker.RecordFailure();

        // Assert
        breaker.State.Should().Be(CircuitState.Open);
        breaker.TryAcquire().Should().BeFalse();
    }

    [TestMethod]
    public void RecordSuccess_ResetsConsecutiveFailureCount()
    {
        // Arrange
        var (breaker, _) = Create(threshold: 3);
        breaker.RecordFailure();
        breaker.RecordFailure();

        // Act
        breaker.RecordSuccess();
        breaker.RecordFailure();
        breaker.RecordFailure();

        // Assert
        breaker.State.Should().Be(CircuitState.Closed);
    }

    [TestMethod]
    public void Reset_ForcesClosed()
    {
        // Arrange
        var (breaker, _) = Create(threshold: 1);
        breaker.RecordFailure();

        // Act
        breaker.Reset();

        // Assert
        breaker.State.Should().Be(CircuitState.Closed);
    }
}
