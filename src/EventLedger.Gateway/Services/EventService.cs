using EventLedger.Gateway.Data;
using EventLedger.Gateway.Infrastructure;
using EventLedger.Gateway.Models;
using EventLedger.Gateway.Observability;
using EventLedger.Gateway.Resilience;

namespace EventLedger.Gateway.Services;

/// <summary>
/// Event ingestion workflow:
///   validate (controller) -> lock(eventId) -> persist PENDING -> apply in Account Service -> mark APPLIED / FAILED.
///
/// Idempotency: the eventId is the primary key. Concurrent duplicates are serialised on a per-eventId lock,
/// so the second request sees the committed result of the first and is answered with a replay (no second
/// downstream call, no second balance change). The Account Service is independently idempotent on eventId,
/// which makes retries (and re-processing of FAILED/PENDING events) safe.
/// </summary>
public sealed class EventService : IEventService
{
    private readonly IEventRepository _repository;
    private readonly IAccountServiceClient _accountService;
    private readonly StripedAsyncLock _locks;
    private readonly MetricsRegistry _metrics;
    private readonly TimeProvider _time;
    private readonly ILogger<EventService> _logger;

    public EventService(
        IEventRepository repository,
        IAccountServiceClient accountService,
        StripedAsyncLock locks,
        MetricsRegistry metrics,
        TimeProvider time,
        ILogger<EventService> logger)
    {
        _repository = repository;
        _accountService = accountService;
        _locks = locks;
        _metrics = metrics;
        _time = time;
        _logger = logger;
    }

    public async Task<SubmitResult> SubmitAsync(ValidatedEvent evt, string traceId, CancellationToken ct)
    {
        using var _ = await _locks.AcquireAsync(evt.EventId, ct);

        var existing = await _repository.GetAsync(evt.EventId, ct);
        if (existing is null)
        {
            var pending = EventRecord.CreatePending(evt, _time.GetUtcNow());
            if (await _repository.TryInsertAsync(pending, ct))
            {
                _logger.LogInformation("Event {EventId} accepted for account {AccountId} ({Type} {Amount} {Currency})",
                    evt.EventId, evt.AccountId, evt.Type, evt.Amount, evt.Currency);
                return await ProcessAsync(pending, traceId, ct);
            }

            // Lost a cross-instance race on the primary key: fall through and treat as existing.
            existing = await _repository.GetAsync(evt.EventId, ct);
        }

        if (existing is null)
        {
            throw new InvalidOperationException($"Event '{evt.EventId}' vanished during submission.");
        }

        if (!existing.IsSamePayloadAs(evt))
        {
            _logger.LogWarning("Event {EventId} resubmitted with a different payload", evt.EventId);
            return new SubmitResult(SubmitOutcome.Conflict, existing,
                Message: $"Event '{evt.EventId}' already exists with a different payload.");
        }

        if (existing.Status == EventStatus.Applied)
        {
            _metrics.Increment(MetricNames.DuplicateEvents);
            _logger.LogInformation("Duplicate submission of event {EventId} ignored (idempotent replay)", evt.EventId);
            return new SubmitResult(SubmitOutcome.Replayed, existing);
        }

        _logger.LogInformation("Re-processing event {EventId} which is in status {Status}", evt.EventId, existing.Status);
        return await ProcessAsync(existing, traceId, ct);
    }

    private async Task<SubmitResult> ProcessAsync(EventRecord record, string traceId, CancellationToken ct)
    {
        var request = new AccountTransactionRequest(
            record.EventId, record.Type, record.Amount, record.Currency, TimeFormat.ToIso(record.EventTimestamp));

        DownstreamResult<AccountTransactionResponse> result;
        try
        {
            result = await _accountService.ApplyTransactionAsync(record.AccountId, request, traceId, ct);
        }
        catch (OperationCanceledException)
        {
            await _repository.UpdateStatusAsync(record.EventId, EventStatus.Failed,
                "Request was cancelled before the transaction was confirmed.", _time.GetUtcNow(), CancellationToken.None);
            throw;
        }

        var now = _time.GetUtcNow();
        if (result.IsSuccess)
        {
            await _repository.UpdateStatusAsync(record.EventId, EventStatus.Applied, null, now, ct);
            _metrics.Increment(MetricNames.EventsCreated);
            _logger.LogInformation("Event {EventId} applied to account {AccountId}", record.EventId, record.AccountId);
            return new SubmitResult(SubmitOutcome.Created,
                record with { Status = EventStatus.Applied, FailureReason = null, ProcessedAt = now });
        }

        // A 404 on the transaction endpoint is a contract violation, not "account not found": treat as rejection.
        var kind = result.Kind == DownstreamFailureKind.NotFound ? DownstreamFailureKind.Rejected : result.Kind;
        var reason = $"{kind}: {result.ErrorMessage}";
        await _repository.UpdateStatusAsync(record.EventId, EventStatus.Failed, reason, now, CancellationToken.None);
        _logger.LogWarning("Event {EventId} could not be applied: {Reason}", record.EventId, reason);
        return new SubmitResult(SubmitOutcome.DownstreamFailed,
            record with { Status = EventStatus.Failed, FailureReason = reason, ProcessedAt = now },
            kind, result.ErrorMessage);
    }

    public Task<EventRecord?> GetAsync(string eventId, CancellationToken ct) =>
        _repository.GetAsync(eventId, ct);

    public Task<IReadOnlyList<EventRecord>> ListByAccountAsync(string accountId, CancellationToken ct) =>
        _repository.ListAppliedByAccountAsync(accountId, ct);
}
