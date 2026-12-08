using EventLedger.Gateway.Infrastructure;
using EventLedger.Gateway.Models;
using EventLedger.Gateway.Services;
using Microsoft.AspNetCore.Mvc;

namespace EventLedger.Gateway.Controllers;

[ApiController]
[Route("events")]
[Produces("application/json")]
public sealed class EventsController(IEventService events) : ControllerBase
{
    /// <summary>Submit a transaction event (idempotent on eventId).</summary>
    /// <remarks>
    /// 201 = newly applied, 200 = idempotent replay of an already-applied event (header Idempotency-Replayed: true).
    /// Send an optional <c>Trace-ID</c> request header; it is echoed back and propagated to the Account Service.
    /// </remarks>
    [HttpPost]
    [ProducesResponseType(typeof(EventResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(EventResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Create([FromBody] EventRequest? request, CancellationToken ct)
    {
        var traceId = HttpContext.GetTraceId();

        if (!ModelState.IsValid || request is null)
        {
            return BadRequest(new ErrorResponse(
                "MALFORMED_JSON",
                "The request body is missing, is not valid JSON, or contains values of the wrong type.",
                traceId));
        }

        var validation = EventRequestValidator.Validate(request);
        if (!validation.IsValid)
        {
            return BadRequest(new ErrorResponse("VALIDATION_ERROR", "Request validation failed.", traceId, validation.Errors));
        }

        var result = await events.SubmitAsync(validation.Event!, traceId, ct);
        switch (result.Outcome)
        {
            case SubmitOutcome.Created:
                return Created($"/events/{Uri.EscapeDataString(result.Event!.EventId)}", EventResponse.From(result.Event));

            case SubmitOutcome.Replayed:
                Response.Headers["Idempotency-Replayed"] = "true";
                return Ok(EventResponse.From(result.Event!));

            case SubmitOutcome.Conflict:
                return Conflict(new ErrorResponse("EVENT_ID_CONFLICT", result.Message!, traceId));

            default:
                var (status, error) = DownstreamErrorMapper.Map(result.FailureKind, result.Message, traceId);
                if (status == StatusCodes.Status503ServiceUnavailable)
                {
                    Response.Headers["Retry-After"] = "5";
                }
                return StatusCode(status, error);
        }
    }

    /// <summary>Retrieve a single event (served from local Gateway storage).</summary>
    [HttpGet("{id}")]
    [ProducesResponseType(typeof(EventResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(string id, CancellationToken ct)
    {
        var record = await events.GetAsync(id, ct);
        return record is null
            ? NotFound(new ErrorResponse("EVENT_NOT_FOUND", $"Event '{id}' was not found.", HttpContext.GetTraceId()))
            : Ok(EventResponse.From(record));
    }

    /// <summary>List applied events of an account ordered by eventTimestamp (not arrival order).</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IEnumerable<EventResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> ListByAccount([FromQuery(Name = "account")] string? account, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(account))
        {
            return BadRequest(new ErrorResponse("VALIDATION_ERROR", "Request validation failed.", HttpContext.GetTraceId(),
                [new FieldError("account", "The 'account' query parameter is required.")]));
        }

        var records = await events.ListByAccountAsync(account, ct);
        return Ok(records.Select(EventResponse.From));
    }
}
