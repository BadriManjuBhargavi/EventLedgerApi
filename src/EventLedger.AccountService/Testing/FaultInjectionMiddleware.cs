using System.Text;
using System.Text.Json;
using EventLedger.AccountService.Infrastructure;
using EventLedger.AccountService.Models;

namespace EventLedger.AccountService.Testing;

/// <summary>
/// Registered only when FaultInjection:Enabled=true. For every /accounts/{accountId}/... request it
///  1. records the request in the journal (method, path, headers, body) so tests can verify what the Gateway sent, and
///  2. applies the active fault for that account, if any (slow / dropped connection / HTTP error / custom body).
/// Everything else - the real handlers, the real database, the real idempotency - is untouched.
/// </summary>
public sealed class FaultInjectionMiddleware(
    RequestDelegate next,
    FaultInjectionState state,
    ILogger<FaultInjectionMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var segments = (context.Request.Path.Value ?? string.Empty).Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2 || !segments[0].Equals("accounts", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var accountId = segments[1];
        var operation = segments.Length >= 3 ? segments[2].ToLowerInvariant() : "account";

        string? body = null;
        if (HttpMethods.IsPost(context.Request.Method) || HttpMethods.IsPut(context.Request.Method))
        {
            context.Request.EnableBuffering();
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8, false, 4096, leaveOpen: true);
            body = await reader.ReadToEndAsync(context.RequestAborted);
            context.Request.Body.Position = 0;
        }

        var rule = state.TryConsume(accountId, operation);

        state.Record(new RecordedRequest(
            DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
            context.Request.Method,
            context.Request.Path.Value ?? string.Empty,
            accountId,
            operation,
            context.Request.Headers.ToDictionary(h => h.Key, h => h.Value.ToString(), StringComparer.OrdinalIgnoreCase),
            body,
            rule?.StatusCode));

        if (rule is null)
        {
            await next(context);
            return;
        }

        logger.LogWarning("Injecting fault for account {AccountId} operation {Operation}: delay {DelayMs}ms, abort {Abort}, status {Status}",
            accountId, operation, rule.DelayMs, rule.Abort, rule.StatusCode);

        if (rule.DelayMs > 0)
        {
            // Honour client disconnects: when the Gateway gives up (timeout) the request is cancelled here and the
            // real handler never runs, exactly like a genuinely slow dependency that the caller abandoned.
            await Task.Delay(rule.DelayMs, context.RequestAborted);
        }

        if (rule.Abort)
        {
            context.Abort();
            return;
        }

        if (rule.StatusCode is { } status)
        {
            context.Response.StatusCode = status;
            context.Response.ContentType = rule.ContentType ?? "application/json";
            var payload = rule.Body ?? JsonSerializer.Serialize(
                new ErrorResponse("INJECTED_FAULT", $"Injected fault (HTTP {status}).", context.GetTraceId()),
                new JsonSerializerOptions(JsonSerializerDefaults.Web));
            await context.Response.WriteAsync(payload);
            return;
        }

        await next(context);
    }
}
