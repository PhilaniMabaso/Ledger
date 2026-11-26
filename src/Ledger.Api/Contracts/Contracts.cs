using Ledger.Core.Domain;

namespace Ledger.Api.Contracts;

public sealed record CreateAdjustmentRequest(
    string? ExternalAdjustmentId,
    string? CustomerId,
    decimal? Amount,
    string? Reason,
    string? OccurredAt,
    string? Notes);

public sealed record AdjustmentResponse(
    string ExternalAdjustmentId,
    string CustomerId,
    decimal Amount,
    string Reason,
    string? Notes,
    DateTime OccurredAt,
    DateTime RecordedAt)
{
    public static AdjustmentResponse From(Adjustment a) => new(
        a.ExternalAdjustmentId, a.CustomerId, a.Amount, a.Reason, a.Notes, a.OccurredAtUtc, a.RecordedAtUtc);
}

public sealed record BalanceResponse(
    string CustomerId,
    decimal Balance,
    DateTime AsOf);
