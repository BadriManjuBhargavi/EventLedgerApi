namespace EventLedger.AccountService.Models;

public sealed record FieldError(string Field, string Message);

public sealed record ErrorResponse(
    string Code,
    string Message,
    string? TraceId,
    IReadOnlyList<FieldError>? Errors = null);
