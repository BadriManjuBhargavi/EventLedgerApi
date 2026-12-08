using EventLedger.Gateway.Data;
using Microsoft.AspNetCore.Mvc;

namespace EventLedger.Gateway.Controllers;

[ApiController]
[Produces("application/json")]
public sealed class HealthController(IEventRepository repository, TimeProvider time) : ControllerBase
{
    /// <summary>
    /// Liveness/readiness of the Gateway itself (own database). The Account Service is deliberately NOT part of
    /// this check, so the Gateway stays "healthy" while degraded and keeps serving local queries.
    /// </summary>
    [HttpGet("/health")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var databaseOk = await repository.PingAsync(ct);
        var body = new
        {
            status = databaseOk ? "Healthy" : "Unhealthy",
            service = "event-gateway",
            timestamp = time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
            checks = new { database = databaseOk ? "Healthy" : "Unhealthy" }
        };
        return StatusCode(databaseOk ? 200 : 503, body);
    }
}
