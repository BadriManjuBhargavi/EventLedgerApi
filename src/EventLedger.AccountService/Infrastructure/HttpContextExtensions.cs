using EventLedger.AccountService.Observability;

namespace EventLedger.AccountService.Infrastructure;

public static class HttpContextExtensions
{
    public static string GetTraceId(this HttpContext context) =>
        context.Items.TryGetValue(RequestObservabilityMiddleware.TraceItemKey, out var value) && value is string id
            ? id
            : context.TraceIdentifier;
}
