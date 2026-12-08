using EventLedger.Automation.Helpers;
using EventLedger.Automation.Models;

namespace EventLedger.Automation.TestData;

/// <summary>
/// Fluent builder for event payloads. Defaults produce a VALID unique CREDIT event; tests then express only
/// what is relevant to the scenario (Arrange stays short and intention-revealing).
/// </summary>
public sealed class EventBuilder
{
    public static readonly DateTimeOffset BaseTime = new(2026, 5, 15, 10, 0, 0, TimeSpan.Zero);

    private readonly EventPayload _payload;

    private EventBuilder(EventPayload payload) => _payload = payload;

    public static EventBuilder New(string? accountId = null) => new(new EventPayload
    {
        EventId = TestIds.NewEventId(),
        AccountId = accountId ?? TestIds.NewAccountId(),
        Type = "CREDIT",
        Amount = 100m,
        Currency = "USD",
        EventTimestamp = Iso(BaseTime),
        Metadata = new Dictionary<string, object?> { ["source"] = "automation", ["batchId"] = "B-9042" }
    });

    public static string Iso(DateTimeOffset value) => value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    public EventBuilder WithEventId(string? id) { _payload.EventId = id; return this; }
    public EventBuilder WithAccountId(string? id) { _payload.AccountId = id; return this; }
    public EventBuilder WithType(string? type) { _payload.Type = type; return this; }
    public EventBuilder WithAmount(decimal? amount) { _payload.Amount = amount; return this; }
    public EventBuilder WithCurrency(string? currency) { _payload.Currency = currency; return this; }
    public EventBuilder WithTimestamp(string? timestamp) { _payload.EventTimestamp = timestamp; return this; }
    public EventBuilder At(DateTimeOffset time) { _payload.EventTimestamp = Iso(time); return this; }
    public EventBuilder AtMinute(int minute) => At(BaseTime.AddMinutes(minute));
    public EventBuilder WithoutMetadata() { _payload.Metadata = null; return this; }
    public EventBuilder WithMetadata(Dictionary<string, object?> metadata) { _payload.Metadata = metadata; return this; }

    public EventBuilder Credit(decimal amount) => WithType("CREDIT").WithAmount(amount);
    public EventBuilder Debit(decimal amount) => WithType("DEBIT").WithAmount(amount);

    public EventPayload Build() => Clone(_payload);

    /// <summary>Signed effect on the balance, computed from what the test submitted (never hard-coded elsewhere).</summary>
    public static decimal SignedAmount(EventPayload payload) => payload.Type == "DEBIT" ? -payload.Amount!.Value : payload.Amount!.Value;

    private static EventPayload Clone(EventPayload p) => new()
    {
        EventId = p.EventId,
        AccountId = p.AccountId,
        Type = p.Type,
        Amount = p.Amount,
        Currency = p.Currency,
        EventTimestamp = p.EventTimestamp,
        Metadata = p.Metadata is null ? null : new Dictionary<string, object?>(p.Metadata)
    };
}
