using EventLedger.Gateway.Resilience;
using Microsoft.AspNetCore.Mvc;

namespace EventLedger.Gateway.Controllers;

/// <summary>Test-support endpoints. They return 404 unless AccountService:AllowAdminReset is true.</summary>
[ApiController]
[Route("admin")]
[Produces("application/json")]
public sealed class AdminController(ICircuitBreaker breaker, AccountServiceOptions options) : ControllerBase
{
    /// <summary>Current circuit-breaker state (test environments only).</summary>
    [HttpGet("circuit")]
    public IActionResult GetCircuit() =>
        options.AllowAdminReset ? Ok(new { state = breaker.State.ToString() }) : NotFound();

    /// <summary>Force the circuit breaker closed (test environments only).</summary>
    [HttpPost("circuit/reset")]
    public IActionResult ResetCircuit()
    {
        if (!options.AllowAdminReset)
        {
            return NotFound();
        }

        breaker.Reset();
        return Ok(new { state = breaker.State.ToString() });
    }
}
