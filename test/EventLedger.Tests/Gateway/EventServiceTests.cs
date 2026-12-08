using EventLedger.Gateway.Data;
using EventLedger.Gateway.Infrastructure;
using EventLedger.Gateway.Models;
using EventLedger.Gateway.Observability;
using EventLedger.Gateway.Resilience;
using EventLedger.Gateway.Services;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace EventLedger.Tests.Gateway;

[TestClass]
public class EventServiceTests
{
    private readonly Mock<IEventRepository> _repository = new();
    private readonly Mock<IAccountServiceClient> _account = new();
    private readonly MetricsRegistry _metrics = new();

    private static ValidatedEvent Event(decimal amount = 100m) => new(
        "evt-001", "acct-123", "CREDIT", amount, "USD",
        DateTimeOffset.Parse("2026-05-15T10:00:00Z"), null);

    private EventService CreateSut() => new(
        _repository.Object, _account.Object, new StripedAsyncLock(), _metrics, TimeProvider.System,
        NullLogger<EventService>.Instance);

    private static DownstreamResult<AccountTransactionResponse> Applied() =>
        DownstreamResult<AccountTransactionResponse>.Success(
            new AccountTransactionResponse("evt-001", "acct-123", "CREDIT", 100m, "USD",
                "2026-05-15T10:00:00Z", 100m, false, null), 201, 1);

    [TestMethod]
    public async Task Submit_NewEvent_PersistsAppliesAndReturnsCreated()
    {
        // Arrange
        _repository.Setup(r => r.GetAsync("evt-001", It.IsAny<CancellationToken>())).ReturnsAsync((EventRecord?)null);
        _repository.Setup(r => r.TryInsertAsync(It.IsAny<EventRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _account.Setup(a => a.ApplyTransactionAsync("acct-123", It.IsAny<AccountTransactionRequest>(), "trace", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Applied());

        // Act
        var result = await CreateSut().SubmitAsync(Event(), "trace", CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(SubmitOutcome.Created);
        result.Event!.Status.Should().Be(EventStatus.Applied);
        _repository.Verify(r => r.UpdateStatusAsync("evt-001", EventStatus.Applied, null, It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()), Times.Once);
        _metrics.GetCounter(MetricNames.EventsCreated).Should().Be(1);
    }

    [TestMethod]
    public async Task Submit_AlreadyAppliedSamePayload_ReplaysWithoutCallingAccountService()
    {
        // Arrange
        var stored = EventRecord.CreatePending(Event(), DateTimeOffset.UtcNow) with { Status = EventStatus.Applied };
        _repository.Setup(r => r.GetAsync("evt-001", It.IsAny<CancellationToken>())).ReturnsAsync(stored);

        // Act
        var result = await CreateSut().SubmitAsync(Event(), "trace", CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(SubmitOutcome.Replayed);
        _account.Verify(a => a.ApplyTransactionAsync(It.IsAny<string>(), It.IsAny<AccountTransactionRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        _metrics.GetCounter(MetricNames.DuplicateEvents).Should().Be(1);
    }

    [TestMethod]
    public async Task Submit_SameEventIdDifferentAmount_ReturnsConflict()
    {
        // Arrange
        var stored = EventRecord.CreatePending(Event(100m), DateTimeOffset.UtcNow) with { Status = EventStatus.Applied };
        _repository.Setup(r => r.GetAsync("evt-001", It.IsAny<CancellationToken>())).ReturnsAsync(stored);

        // Act
        var result = await CreateSut().SubmitAsync(Event(999m), "trace", CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(SubmitOutcome.Conflict);
        _account.VerifyNoOtherCalls();
    }

    [TestMethod]
    public async Task Submit_DownstreamUnavailable_MarksFailedAndReportsFailure()
    {
        // Arrange
        _repository.Setup(r => r.GetAsync("evt-001", It.IsAny<CancellationToken>())).ReturnsAsync((EventRecord?)null);
        _repository.Setup(r => r.TryInsertAsync(It.IsAny<EventRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _account.Setup(a => a.ApplyTransactionAsync(It.IsAny<string>(), It.IsAny<AccountTransactionRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DownstreamResult<AccountTransactionResponse>.Failure(DownstreamFailureKind.Unavailable, "boom", 503, 3));

        // Act
        var result = await CreateSut().SubmitAsync(Event(), "trace", CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(SubmitOutcome.DownstreamFailed);
        result.FailureKind.Should().Be(DownstreamFailureKind.Unavailable);
        _repository.Verify(r => r.UpdateStatusAsync("evt-001", EventStatus.Failed, It.Is<string?>(s => s!.Contains("boom")), It.IsAny<DateTimeOffset?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [TestMethod]
    public async Task Submit_PreviouslyFailedEvent_IsReprocessedAndCanSucceed()
    {
        // Arrange
        var failed = EventRecord.CreatePending(Event(), DateTimeOffset.UtcNow) with { Status = EventStatus.Failed, FailureReason = "Unavailable: x" };
        _repository.Setup(r => r.GetAsync("evt-001", It.IsAny<CancellationToken>())).ReturnsAsync(failed);
        _account.Setup(a => a.ApplyTransactionAsync(It.IsAny<string>(), It.IsAny<AccountTransactionRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Applied());

        // Act
        var result = await CreateSut().SubmitAsync(Event(), "trace", CancellationToken.None);

        // Assert
        result.Outcome.Should().Be(SubmitOutcome.Created);
        result.Event!.FailureReason.Should().BeNull();
    }

    [TestMethod]
    public async Task Submit_DownstreamNotFoundOnTransaction_IsTreatedAsRejected()
    {
        // Arrange
        _repository.Setup(r => r.GetAsync("evt-001", It.IsAny<CancellationToken>())).ReturnsAsync((EventRecord?)null);
        _repository.Setup(r => r.TryInsertAsync(It.IsAny<EventRecord>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _account.Setup(a => a.ApplyTransactionAsync(It.IsAny<string>(), It.IsAny<AccountTransactionRequest>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(DownstreamResult<AccountTransactionResponse>.Failure(DownstreamFailureKind.NotFound, "no route", 404, 1));

        // Act
        var result = await CreateSut().SubmitAsync(Event(), "trace", CancellationToken.None);

        // Assert
        result.FailureKind.Should().Be(DownstreamFailureKind.Rejected);
    }
}
