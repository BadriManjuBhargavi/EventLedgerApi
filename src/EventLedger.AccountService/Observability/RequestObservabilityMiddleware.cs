using System.Diagnostics;
using System.Text.RegularExpressions;
using EventLedger.AccountService.Models;

namespace EventLedger.AccountService.Observability;

/// <summary>
/// Cross-cutting concerns for every request:
///  * resolves (or creates) the Trace-ID and echoes it on the response,
///  * pushes it into the logging scope so every structured log line carries "traceId",
///  * records request count / failure count / latency metrics,
///  * converts any unhandled exception into a controlled 500 body (no stack-trace leakage).
/// </summary>
public sealed partial class RequestObservabilityMiddleware(
    RequestDelegate next,
    MetricsRegistry metrics,
    ILogger<RequestObservabilityMiddleware> logger)
{
    public const string TraceHeader = "Trace-ID";
    public const string TraceItemKey = "TraceId";

    [GeneratedRegex(@"^[A-Za-z0-9._:\-]{1,128}$")]
    private static partial Regex ValidTraceId();

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[TraceHeader].FirstOrDefault();
        var traceId = incoming is not null && ValidTraceId().IsMatch(incoming) ? incoming : Guid.NewGuid().ToString("N");
        context.Items[TraceItemKey] = traceId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[TraceHeader] = traceId;
            return Task.CompletedTask;
        });

        var path = context.Request.Path.Value ?? "/";
        var quiet = path.StartsWith("/health", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith("/metrics", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith("/swagger", StringComparison.OrdinalIgnoreCase);

        using var scope = logger.BeginScope(new Dictionary<string, object> { ["trace_id"] = traceId });
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            context.Response.StatusCode = 499;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception while processing {Method} {Path}", context.Request.Method, path);
            if (!context.Response.HasStarted)
            {
                context.Response.Clear();
                context.Response.StatusCode = StatusCodes.Status500InternalServerError;
                await context.Response.WriteAsJsonAsync(
                    new ErrorResponse("INTERNAL_ERROR", "An unexpected error occurred.", traceId));
            }
        }
        finally
        {
            stopwatch.Stop();
            var status = context.Response.StatusCode;
            if (!quiet)
            {
                metrics.Increment(MetricNames.Requests);
                metrics.Increment(MetricNames.RequestDurationMsCount);
                metrics.Increment(MetricNames.RequestDurationMsSum, stopwatch.ElapsedMilliseconds);
                if (status >= 500)
                {
                    metrics.Increment(MetricNames.RequestFailures);
                }

                logger.LogInformation("HTTP {Method} {Path} responded {StatusCode} in {ElapsedMs}ms",
                    context.Request.Method, path, status, stopwatch.ElapsedMilliseconds);
            }
        }
    }
}
