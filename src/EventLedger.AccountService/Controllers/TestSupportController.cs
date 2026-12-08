using EventLedger.AccountService.Infrastructure;
using EventLedger.AccountService.Models;
using EventLedger.AccountService.Testing;
using Microsoft.AspNetCore.Mvc;

namespace EventLedger.AccountService.Controllers;

/// <summary>
/// Test-support endpoints used by the automation suite to simulate dependency failures against the REAL service.
/// All of them return 404 unless FaultInjection:Enabled=true (never enabled by default).
/// </summary>
[ApiController]
[Route("admin")]
[Produces("application/json")]
public sealed class TestSupportController(FaultInjectionState state, FaultInjectionOptions options) : ControllerBase
{
    /// <summary>Activate a fault for one account (slow, dropped connection, HTTP error, custom body; limited or unlimited).</summary>
    [HttpPut("faults")]
    [ProducesResponseType(typeof(FaultRule), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    public IActionResult SetFault([FromBody] FaultRule? rule)
    {
        if (!options.Enabled)
        {
            return NotFound();
        }

        if (rule is null || string.IsNullOrWhiteSpace(rule.AccountId))
        {
            return BadRequest(new ErrorResponse("VALIDATION_ERROR", "accountId is required.", HttpContext.GetTraceId(),
                [new FieldError("accountId", "accountId is required.")]));
        }

        state.Set(rule);
        return Ok(rule);
    }

    /// <summary>Remove the fault of one account.</summary>
    [HttpDelete("faults/{accountId}")]
    public IActionResult ClearFault(string accountId)
    {
        if (!options.Enabled)
        {
            return NotFound();
        }

        state.Clear(accountId);
        return NoContent();
    }

    /// <summary>Remove every fault.</summary>
    [HttpDelete("faults")]
    public IActionResult ClearAllFaults()
    {
        if (!options.Enabled)
        {
            return NotFound();
        }

        state.ClearAll();
        return NoContent();
    }

    /// <summary>Requests received for an account (method, path, headers, body) - lets tests verify the Gateway's real calls.</summary>
    [HttpGet("requests")]
    [ProducesResponseType(typeof(IEnumerable<RecordedRequest>), StatusCodes.Status200OK)]
    public IActionResult GetRequests([FromQuery] string? accountId) =>
        options.Enabled ? Ok(state.Query(accountId)) : NotFound();

    /// <summary>Clear the request journal.</summary>
    [HttpDelete("requests")]
    public IActionResult ClearRequests()
    {
        if (!options.Enabled)
        {
            return NotFound();
        }

        state.ClearJournal();
        return NoContent();
    }
}
