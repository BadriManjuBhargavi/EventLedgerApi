using EventLedger.AccountService.Data;
using Microsoft.AspNetCore.Mvc;

namespace EventLedger.AccountService.Controllers;

[ApiController]
[Produces("application/json")]
public sealed class HealthController(IAccountLedgerStore store, TimeProvider time) : ControllerBase
{
    /// <summary>Health of the Account Service and its own database.</summary>
    [HttpGet("/health")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Get(CancellationToken ct)
    {
        var databaseOk = await store.PingAsync(ct);
        var body = new
        {
            status = databaseOk ? "Healthy" : "Unhealthy",
            service = "account-service",
            timestamp = time.GetUtcNow().UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
            checks = new { database = databaseOk ? "Healthy" : "Unhealthy" }
        };
        return StatusCode(databaseOk ? 200 : 503, body);
    }
}
