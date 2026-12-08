using EventLedger.Gateway.Models;
using EventLedger.Gateway.Resilience;

namespace EventLedger.Gateway.Services;

/// <summary>Translates a downstream failure into a deliberate, documented Gateway response (never a bare 500).</summary>
public static class DownstreamErrorMapper
{
    public static (int Status, ErrorResponse Error) Map(DownstreamFailureKind kind, string? message, string traceId) => kind switch
    {
        DownstreamFailureKind.NotFound => (StatusCodes.Status404NotFound,
            new ErrorResponse("ACCOUNT_NOT_FOUND", message ?? "The account was not found.", traceId)),

        DownstreamFailureKind.Rejected => (StatusCodes.Status422UnprocessableEntity,
            new ErrorResponse("TRANSACTION_REJECTED", message ?? "The Account Service rejected the transaction.", traceId)),

        DownstreamFailureKind.Timeout => (StatusCodes.Status503ServiceUnavailable,
            new ErrorResponse("DOWNSTREAM_TIMEOUT", "The Account Service did not respond in time. Please retry later.", traceId)),

        DownstreamFailureKind.CircuitOpen => (StatusCodes.Status503ServiceUnavailable,
            new ErrorResponse("CIRCUIT_OPEN", "The Account Service is temporarily unavailable (circuit open). Please retry later.", traceId)),

        DownstreamFailureKind.InvalidResponse => (StatusCodes.Status503ServiceUnavailable,
            new ErrorResponse("DOWNSTREAM_INVALID_RESPONSE", "The Account Service returned an unexpected response.", traceId)),

        _ => (StatusCodes.Status503ServiceUnavailable,
            new ErrorResponse("DOWNSTREAM_UNAVAILABLE", "The Account Service is unavailable. Please retry later.", traceId))
    };
}
