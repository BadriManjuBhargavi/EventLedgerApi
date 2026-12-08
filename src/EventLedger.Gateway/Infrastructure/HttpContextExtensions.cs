using EventLedger.Gateway.Observability;

namespace EventLedger.Gateway.Infrastructure;

public static class HttpContextExtensions
{
    public static string GetTraceId(this HttpContext context) =>
        context.Items.TryGetValue(RequestObservabilityMiddleware.TraceItemKey, out var value) && value is string id
            ? id
            : context.TraceIdentifier;
}
