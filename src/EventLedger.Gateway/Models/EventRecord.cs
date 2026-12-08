using System.Text.Json;
using EventLedger.Gateway.Infrastructure;

namespace EventLedger.Gateway.Models;

public enum EventStatus
{
    Pending,
    Applied,
    Failed
}

/// <summary>Persisted event (owned exclusively by the Gateway database).</summary>
public sealed record EventRecord(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    DateTimeOffset EventTimestamp,
    string? MetadataJson,
    EventStatus Status,
    string? FailureReason,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? ProcessedAt)
{
    public static EventRecord CreatePending(ValidatedEvent e, DateTimeOffset now) =>
        new(e.EventId, e.AccountId, e.Type, e.Amount, e.Currency, e.EventTimestamp, e.MetadataJson,
            EventStatus.Pending, null, now, null);

    /// <summary>Idempotency comparison: metadata is informational and intentionally ignored.</summary>
    public bool IsSamePayloadAs(ValidatedEvent e) =>
        AccountId == e.AccountId
        && Type == e.Type
        && Amount == e.Amount
        && Currency == e.Currency
        && EventTimestamp.UtcDateTime == e.EventTimestamp.UtcDateTime;
}

public sealed record EventResponse(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    string EventTimestamp,
    JsonElement? Metadata,
    string Status,
    string? FailureReason,
    string ReceivedAt,
    string? ProcessedAt)
{
    public static EventResponse From(EventRecord r)
    {
        JsonElement? metadata = null;
        if (!string.IsNullOrEmpty(r.MetadataJson))
        {
            using var doc = JsonDocument.Parse(r.MetadataJson);
            metadata = doc.RootElement.Clone();
        }

        return new EventResponse(
            r.EventId, r.AccountId, r.Type, r.Amount, r.Currency,
            TimeFormat.ToIso(r.EventTimestamp), metadata,
            r.Status.ToString().ToUpperInvariant(), r.FailureReason,
            TimeFormat.ToIso(r.ReceivedAt),
            r.ProcessedAt is null ? null : TimeFormat.ToIso(r.ProcessedAt.Value));
    }
}
