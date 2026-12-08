using EventLedger.Gateway.Infrastructure;
using EventLedger.Gateway.Models;
using EventLedger.Gateway.Resilience;
using EventLedger.Gateway.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventLedger.Gateway.Controllers;

[ApiController]
[Route("accounts")]
[Produces("application/json")]
public sealed class AccountsController(IAccountServiceClient accountService) : ControllerBase
{
    /// <summary>Retrieve an account balance through the Account Service (downstream-dependent).</summary>
    [HttpGet("{accountId}/balance")]
    [ProducesResponseType(typeof(AccountBalanceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> GetBalance(string accountId, CancellationToken ct)
    {
        var traceId = HttpContext.GetTraceId();
        var result = await accountService.GetBalanceAsync(accountId, traceId, ct);
        if (result.IsSuccess)
        {
            return Ok(result.Value);
        }

        var (status, error) = DownstreamErrorMapper.Map(result.Kind, result.ErrorMessage, traceId);
        if (status == StatusCodes.Status503ServiceUnavailable)
        {
            Response.Headers["Retry-After"] = "5";
        }
        return StatusCode(status, error);
    }
}
