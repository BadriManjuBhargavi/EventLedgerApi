namespace EventLedger.Gateway.Models;

public sealed record ValidatedEvent(
    string EventId,
    string AccountId,
    string Type,
    decimal Amount,
    string Currency,
    DateTimeOffset EventTimestamp,
    string? MetadataJson);
