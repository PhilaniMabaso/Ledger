using Ledger.Api.Contracts;
using Ledger.Api.Validation;
using Ledger.Core;
using Ledger.Core.Abstractions;
using Ledger.Core.Domain;
using Microsoft.AspNetCore.Mvc;

namespace Ledger.Api.Controllers;

[ApiController]
[Route("ledger")]
[Produces("application/json")]
public sealed class LedgerController(LedgerService ledger, IClock clock) : ControllerBase
{
    public const string ReplayedHeader = "Idempotent-Replayed";
    private const int MaxRecent = 100;

    [HttpPost("adjustments")]
    [ProducesResponseType<AdjustmentResponse>(StatusCodes.Status201Created)]
    [ProducesResponseType<AdjustmentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> CreateAdjustment([FromBody] CreateAdjustmentRequest request, CancellationToken ct)
    {
        var validation = CreateAdjustmentValidator.Validate(request, clock.UtcNow);
        if (!validation.IsValid)
            return ValidationErrors(validation.Errors);

        var outcome = await ledger.RecordAsync(validation.Adjustment!, ct);
        var body = AdjustmentResponse.From(outcome.Adjustment);

        switch (outcome.Status)
        {
            case RecordStatus.Created:
                return CreatedAtAction(nameof(GetAdjustment), new { externalAdjustmentId = body.ExternalAdjustmentId }, body);

            case RecordStatus.AlreadyRecorded:
                Response.Headers[ReplayedHeader] = "true";
                return Ok(body);

            case RecordStatus.Conflict:
                return Problem(
                    statusCode: StatusCodes.Status409Conflict,
                    title: "externalAdjustmentId already used",
                    detail: $"Adjustment '{body.ExternalAdjustmentId}' already exists with a different customer or amount.");

            default:
                throw new InvalidOperationException($"Unexpected outcome {outcome.Status}.");
        }
    }

    [HttpGet("adjustments/{externalAdjustmentId}")]
    [ProducesResponseType<AdjustmentResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAdjustment(string externalAdjustmentId, CancellationToken ct)
    {
        var adjustment = await ledger.GetByExternalIdAsync(externalAdjustmentId.Trim(), ct);
        return adjustment is null ? NotFound() : Ok(AdjustmentResponse.From(adjustment));
    }

    [HttpGet("customers/{customerId}/balance")]
    [ProducesResponseType<BalanceResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetBalance(string customerId, CancellationToken ct)
    {
        customerId = customerId.Trim();
        if (!CreateAdjustmentValidator.IsValidCustomerId(customerId, out var error))
            return CustomerIdProblem(error!);

        var balance = await ledger.GetBalanceAsync(customerId, ct);
        return Ok(new BalanceResponse(balance.CustomerId, balance.Balance, balance.AsOfUtc));
    }

    [HttpGet("customers/{customerId}/adjustments")]
    [ProducesResponseType<IReadOnlyList<AdjustmentResponse>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetRecentAdjustments(string customerId, [FromQuery] int take = 20, CancellationToken ct = default)
    {
        customerId = customerId.Trim();
        if (!CreateAdjustmentValidator.IsValidCustomerId(customerId, out var error))
            return CustomerIdProblem(error!);

        var recent = await ledger.GetRecentAsync(customerId, Math.Clamp(take, 1, MaxRecent), ct);
        return Ok(recent.Select(AdjustmentResponse.From).ToList());
    }

    private IActionResult CustomerIdProblem(string error) =>
        ValidationErrors(new Dictionary<string, string[]> { ["customerId"] = [error] });

    private IActionResult ValidationErrors(IDictionary<string, string[]> errors)
    {
        foreach (var (field, messages) in errors)
            foreach (var message in messages)
                ModelState.AddModelError(field, message);
        return ValidationProblem(ModelState);
    }
}
