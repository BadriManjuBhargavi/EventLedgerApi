using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using EventLedger.Gateway.Observability;

namespace EventLedger.Gateway.Resilience;

/// <summary>
/// Typed HTTP client for the Account Service with three resilience layers:
///   1. per-attempt timeout,
///   2. retry with exponential backoff for transient failures (timeouts, connection errors, 5xx/408/429),
///   3. circuit breaker (fail fast while the downstream is known to be unhealthy).
/// Retrying a POST is safe because the Account Service is idempotent on eventId.
/// 4xx answers (other than 408/429) are never retried: the downstream is alive and has rejected the request.
/// </summary>
public sealed class AccountServiceClient : IAccountServiceClient
{
    public const string TraceHeader = "Trace-ID";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly HttpClient _http;
    private readonly AccountServiceOptions _options;
    private readonly ICircuitBreaker _breaker;
    private readonly MetricsRegistry _metrics;
    private readonly ILogger<AccountServiceClient> _logger;

    public AccountServiceClient(
        HttpClient http,
        AccountServiceOptions options,
        ICircuitBreaker breaker,
        MetricsRegistry metrics,
        ILogger<AccountServiceClient> logger)
    {
        _http = http;
        _options = options;
        _breaker = breaker;
        _metrics = metrics;
        _logger = logger;
    }

    public Task<DownstreamResult<AccountTransactionResponse>> ApplyTransactionAsync(
        string accountId, AccountTransactionRequest request, string traceId, CancellationToken ct) =>
        SendAsync<AccountTransactionResponse>(
            "apply-transaction",
            () => new HttpRequestMessage(HttpMethod.Post, $"accounts/{Uri.EscapeDataString(accountId)}/transactions")
            {
                Content = new StringContent(JsonSerializer.Serialize(request, Json), Encoding.UTF8, "application/json")
            },
            traceId, ct);

    public Task<DownstreamResult<AccountBalanceResponse>> GetBalanceAsync(
        string accountId, string traceId, CancellationToken ct) =>
        SendAsync<AccountBalanceResponse>(
            "get-balance",
            () => new HttpRequestMessage(HttpMethod.Get, $"accounts/{Uri.EscapeDataString(accountId)}/balance"),
            traceId, ct);

    private async Task<DownstreamResult<T>> SendAsync<T>(
        string operation, Func<HttpRequestMessage> requestFactory, string traceId, CancellationToken ct)
    {
        if (!_breaker.TryAcquire())
        {
            _metrics.Increment(MetricNames.CircuitOpenRejections);
            PublishCircuitState();
            _logger.LogWarning("Circuit is open; rejecting downstream operation {Operation} without calling the Account Service", operation);
            return DownstreamResult<T>.Failure(DownstreamFailureKind.CircuitOpen,
                "The Account Service circuit breaker is open.");
        }

        var maxAttempts = 1 + Math.Max(0, _options.MaxRetries);
        DownstreamResult<T>? last = null;

        try
        {
            for (var attempt = 1; attempt <= maxAttempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                _metrics.Increment(MetricNames.DownstreamCalls);

                var result = await SendOnceAsync<T>(operation, requestFactory, traceId, attempt, ct);
                if (!IsRetryable(result.Kind))
                {
                    // Success, or a definitive answer from a live service: the dependency is healthy.
                    _breaker.RecordSuccess();
                    PublishCircuitState();
                    return result;
                }

                _metrics.Increment(MetricNames.DownstreamFailures);
                last = result;

                if (attempt < maxAttempts)
                {
                    _metrics.Increment(MetricNames.DownstreamRetries);
                    var delay = TimeSpan.FromMilliseconds(_options.RetryBaseDelayMs * Math.Pow(2, attempt - 1));
                    _logger.LogWarning(
                        "Downstream {Operation} attempt {Attempt}/{MaxAttempts} failed ({Kind}: {Error}); retrying in {DelayMs}ms",
                        operation, attempt, maxAttempts, result.Kind, result.ErrorMessage, (int)delay.TotalMilliseconds);
                    await Task.Delay(delay, ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            _breaker.Abandon();
            throw;
        }

        _breaker.RecordFailure();
        PublishCircuitState();
        _logger.LogError("Downstream {Operation} failed after {Attempts} attempts: {Kind} {Error}",
            operation, maxAttempts, last!.Kind, last.ErrorMessage);
        return DownstreamResult<T>.Failure(last.Kind, last.ErrorMessage, last.StatusCode, maxAttempts);
    }

    private async Task<DownstreamResult<T>> SendOnceAsync<T>(
        string operation, Func<HttpRequestMessage> requestFactory, string traceId, int attempt, CancellationToken ct)
    {
        using var request = requestFactory();
        request.Headers.TryAddWithoutValidation(TraceHeader, traceId);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(_options.TimeoutMs));

        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, timeout.Token);
            var status = (int)response.StatusCode;
            var body = await response.Content.ReadAsStringAsync(timeout.Token);

            if (response.IsSuccessStatusCode)
            {
                try
                {
                    var value = JsonSerializer.Deserialize<T>(body, Json);
                    return value is null
                        ? DownstreamResult<T>.Failure(DownstreamFailureKind.InvalidResponse, "Empty response body.", status, attempt)
                        : DownstreamResult<T>.Success(value, status, attempt);
                }
                catch (JsonException ex)
                {
                    return DownstreamResult<T>.Failure(DownstreamFailureKind.InvalidResponse,
                        $"Response could not be parsed: {ex.Message}", status, attempt);
                }
            }

            var message = ExtractMessage(body) ?? $"Account Service responded with HTTP {status}.";
            if (status == 404)
            {
                return DownstreamResult<T>.Failure(DownstreamFailureKind.NotFound, message, status, attempt);
            }

            if (status >= 500 || status == 408 || status == 429)
            {
                return DownstreamResult<T>.Failure(DownstreamFailureKind.Unavailable, message, status, attempt);
            }

            return DownstreamResult<T>.Failure(DownstreamFailureKind.Rejected, message, status, attempt);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return DownstreamResult<T>.Failure(DownstreamFailureKind.Timeout,
                $"Account Service did not respond within {_options.TimeoutMs}ms.", null, attempt);
        }
        catch (HttpRequestException ex)
        {
            return DownstreamResult<T>.Failure(DownstreamFailureKind.Unavailable,
                $"Account Service is unreachable: {ex.Message}", null, attempt);
        }
    }

    private static bool IsRetryable(DownstreamFailureKind kind) =>
        kind is DownstreamFailureKind.Unavailable or DownstreamFailureKind.Timeout;

    private static string? ExtractMessage(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("message", out var message) &&
                message.ValueKind == JsonValueKind.String)
            {
                return message.GetString();
            }
        }
        catch (JsonException)
        {
            // fall through
        }

        return null;
    }

    private void PublishCircuitState() => _metrics.SetGauge(MetricNames.CircuitState, (long)_breaker.State);
}
