using EventLedger.Gateway.Observability;
using Microsoft.AspNetCore.Mvc;

namespace EventLedger.Gateway.Controllers;

[ApiController]
public sealed class MetricsController(MetricsRegistry metrics) : ControllerBase
{
    /// <summary>Custom metrics (request count, failures, latency, downstream failures, circuit state) in Prometheus text format.</summary>
    [HttpGet("/metrics")]
    [Produces("text/plain")]
    public ContentResult Get() => Content(metrics.RenderPrometheus(), "text/plain; version=0.0.4");
}
