using System.Text.Json;

namespace EventLedger.Gateway.Models;

/// <summary>
/// Inbound payload. Everything is nullable on purpose: "missing field" is a validation concern that must
/// produce a precise 400 body, not a model-binding exception.
/// </summary>
public sealed class EventRequest
{
    public string? EventId { get; set; }
    public string? AccountId { get; set; }
    public string? Type { get; set; }
    public decimal? Amount { get; set; }
    public string? Currency { get; set; }
    public string? EventTimestamp { get; set; }
    public JsonElement? Metadata { get; set; }
}
