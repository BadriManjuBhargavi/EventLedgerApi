namespace EventLedger.Gateway.Resilience;

public enum DownstreamFailureKind
{
    None,
    NotFound,
    Rejected,
    Unavailable,
    Timeout,
    CircuitOpen,
    InvalidResponse
}

public sealed class DownstreamResult<T>
{
    public DownstreamFailureKind Kind { get; init; }
    public int? StatusCode { get; init; }
    public T? Value { get; init; }
    public string? ErrorMessage { get; init; }
    public int Attempts { get; init; }

    public bool IsSuccess => Kind == DownstreamFailureKind.None;

    public static DownstreamResult<T> Success(T value, int statusCode, int attempts) =>
        new() { Kind = DownstreamFailureKind.None, Value = value, StatusCode = statusCode, Attempts = attempts };

    public static DownstreamResult<T> Failure(DownstreamFailureKind kind, string? message, int? statusCode = null, int attempts = 0) =>
        new() { Kind = kind, ErrorMessage = message, StatusCode = statusCode, Attempts = attempts };
}
