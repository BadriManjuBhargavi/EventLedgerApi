using EventLedger.AccountService.Data;
using EventLedger.AccountService.Infrastructure;
using EventLedger.AccountService.Models;
using EventLedger.AccountService.Observability;
using Microsoft.AspNetCore.Mvc;

namespace EventLedger.AccountService.Controllers;

/// <summary>Internal API: must be called by the Event Gateway, not by external clients.</summary>
[ApiController]
[Route("accounts")]
[Produces("application/json")]
public sealed class AccountsController(
    IAccountLedgerStore store,
    MetricsRegistry metrics,
    ILogger<AccountsController> logger) : ControllerBase
{
    /// <summary>Apply a CREDIT/DEBIT transaction (idempotent on eventId).</summary>
    /// <remarks>201 = applied, 200 = duplicate (balance unchanged), 409 = same eventId with a different payload, 422 = currency mismatch.</remarks>
    [HttpPost("{accountId}/transactions")]
    [ProducesResponseType(typeof(TransactionResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(TransactionResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status422UnprocessableEntity)]
    public async Task<IActionResult> ApplyTransaction(
        string accountId, [FromBody] ApplyTransactionRequest? request, CancellationToken ct)
    {
        var traceId = HttpContext.GetTraceId();

        if (!ModelState.IsValid || request is null)
        {
            metrics.Increment(MetricNames.RejectedTransactions);
            return BadRequest(new ErrorResponse("MALFORMED_JSON",
                "The request body is missing, is not valid JSON, or contains values of the wrong type.", traceId));
        }

        var validation = TransactionRequestValidator.Validate(accountId, request);
        if (!validation.IsValid)
        {
            metrics.Increment(MetricNames.RejectedTransactions);
            return BadRequest(new ErrorResponse("VALIDATION_ERROR", "Request validation failed.", traceId, validation.Errors));
        }

        var result = await store.ApplyAsync(validation.Transaction!, ct);
        switch (result.Status)
        {
            case ApplyStatus.Applied:
                metrics.Increment(MetricNames.TransactionsApplied);
                logger.LogInformation("Applied {Type} {Amount} {Currency} to account {AccountId} (event {EventId}); balance now {Balance}",
                    result.Transaction!.Type, result.Transaction.Amount, result.Transaction.Currency,
                    result.Transaction.AccountId, result.Transaction.EventId, result.Account!.Balance);
                return StatusCode(StatusCodes.Status201Created,
                    TransactionResponse.From(result.Transaction, result.Account, duplicate: false));

            case ApplyStatus.Duplicate:
                metrics.Increment(MetricNames.DuplicateTransactions);
                logger.LogInformation("Duplicate transaction for event {EventId} ignored; balance unchanged", result.Transaction!.EventId);
                return Ok(TransactionResponse.From(result.Transaction, result.Account!, duplicate: true));

            case ApplyStatus.Conflict:
                metrics.Increment(MetricNames.RejectedTransactions);
                return Conflict(new ErrorResponse("EVENT_CONFLICT", result.Message!, traceId));

            default:
                metrics.Increment(MetricNames.RejectedTransactions);
                return UnprocessableEntity(new ErrorResponse("CURRENCY_MISMATCH", result.Message!, traceId));
        }
    }

    /// <summary>Current balance of an account.</summary>
    [HttpGet("{accountId}/balance")]
    [ProducesResponseType(typeof(BalanceResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetBalance(string accountId, CancellationToken ct)
    {
        var account = await store.GetAccountAsync(accountId, ct);
        return account is null ? AccountNotFound(accountId) : Ok(BalanceResponse.From(account));
    }

    /// <summary>Account information.</summary>
    [HttpGet("{accountId}")]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAccount(string accountId, CancellationToken ct)
    {
        var account = await store.GetAccountAsync(accountId, ct);
        return account is null ? AccountNotFound(accountId) : Ok(AccountResponse.From(account));
    }

    private IActionResult AccountNotFound(string accountId) =>
        NotFound(new ErrorResponse("ACCOUNT_NOT_FOUND", $"Account '{accountId}' was not found.", HttpContext.GetTraceId()));
}
