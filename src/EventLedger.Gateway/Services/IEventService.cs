using EventLedger.Gateway.Models;
using EventLedger.Gateway.Resilience;

namespace EventLedger.Gateway.Services;

public enum SubmitOutcome
{
    /// <summary>First successful application of the event (HTTP 201).</summary>
    Created,
    /// <summary>Same eventId + same payload already applied: idempotent replay (HTTP 200).</summary>
    Replayed,
    /// <summary>Same eventId but different payload (HTTP 409).</summary>
    Conflict,
    /// <summary>The Account Service could not apply the transaction.</summary>
    DownstreamFailed
}

public sealed record SubmitResult(
    SubmitOutcome Outcome,
    EventRecord? Event = null,
    DownstreamFailureKind FailureKind = DownstreamFailureKind.None,
    string? Message = null);

public interface IEventService
{
    Task<SubmitResult> SubmitAsync(ValidatedEvent evt, string traceId, CancellationToken ct);

    Task<EventRecord?> GetAsync(string eventId, CancellationToken ct);

    Task<IReadOnlyList<EventRecord>> ListByAccountAsync(string accountId, CancellationToken ct);
}
