using System.Text.Json;
using System.Text.RegularExpressions;
using EventLedger.Gateway.Infrastructure;

namespace EventLedger.Gateway.Models;

public sealed class ValidationResult
{
    public IReadOnlyList<FieldError> Errors { get; init; } = [];
    public ValidatedEvent? Event { get; init; }
    public bool IsValid => Errors.Count == 0 && Event is not null;
}

public static partial class EventRequestValidator
{
    public const int MaxIdLength = 128;
    public static readonly string[] AllowedTypes = ["CREDIT", "DEBIT"];

    [GeneratedRegex("^[A-Z]{3}$")]
    private static partial Regex CurrencyPattern();

    public static ValidationResult Validate(EventRequest request)
    {
        var errors = new List<FieldError>();

        if (string.IsNullOrWhiteSpace(request.EventId))
            errors.Add(new FieldError("eventId", "eventId is required and must be a non-empty string."));
        else if (request.EventId.Length > MaxIdLength)
            errors.Add(new FieldError("eventId", $"eventId must not exceed {MaxIdLength} characters."));

        if (string.IsNullOrWhiteSpace(request.AccountId))
            errors.Add(new FieldError("accountId", "accountId is required and must be a non-empty string."));
        else if (request.AccountId.Length > MaxIdLength)
            errors.Add(new FieldError("accountId", $"accountId must not exceed {MaxIdLength} characters."));

        if (string.IsNullOrWhiteSpace(request.Type))
            errors.Add(new FieldError("type", "type is required and must be CREDIT or DEBIT."));
        else if (!AllowedTypes.Contains(request.Type))
            errors.Add(new FieldError("type", "type must be either CREDIT or DEBIT."));

        if (request.Amount is null)
            errors.Add(new FieldError("amount", "amount is required."));
        else if (request.Amount <= 0)
            errors.Add(new FieldError("amount", "amount must be greater than 0."));

        if (string.IsNullOrWhiteSpace(request.Currency))
            errors.Add(new FieldError("currency", "currency is required and must be a non-empty string."));
        else if (!CurrencyPattern().IsMatch(request.Currency))
            errors.Add(new FieldError("currency", "currency must be a valid 3-letter upper-case ISO-4217 code, e.g. USD."));

        var timestamp = default(DateTimeOffset);
        if (string.IsNullOrWhiteSpace(request.EventTimestamp))
            errors.Add(new FieldError("eventTimestamp", "eventTimestamp is required."));
        else if (!TimeFormat.TryParseIso(request.EventTimestamp, out timestamp))
            errors.Add(new FieldError("eventTimestamp",
                "eventTimestamp must be a valid ISO-8601 timestamp with a Z or offset, e.g. 2026-05-15T14:02:11Z."));

        string? metadataJson = null;
        if (request.Metadata is { } metadata && metadata.ValueKind != JsonValueKind.Null)
        {
            if (metadata.ValueKind != JsonValueKind.Object)
                errors.Add(new FieldError("metadata", "metadata must be a JSON object when supplied."));
            else
                metadataJson = metadata.GetRawText();
        }

        if (errors.Count > 0)
        {
            return new ValidationResult { Errors = errors };
        }

        return new ValidationResult
        {
            Event = new ValidatedEvent(
                request.EventId!, request.AccountId!, request.Type!, request.Amount!.Value,
                request.Currency!, timestamp, metadataJson)
        };
    }
}
