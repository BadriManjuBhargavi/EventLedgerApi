namespace EventLedger.Gateway.Models;

public sealed record FieldError(string Field, string Message);

/// <summary>Uniform error body returned by every Gateway endpoint.</summary>
public sealed record ErrorResponse(
    string Code,
    string Message,
    string? TraceId,
    IReadOnlyList<FieldError>? Errors = null);
