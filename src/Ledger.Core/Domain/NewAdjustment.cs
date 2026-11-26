namespace Ledger.Core.Domain;

public sealed record NewAdjustment(
    string ExternalAdjustmentId,
    string CustomerId,
    decimal Amount,
    string Reason,
    string? Notes,
    DateTime OccurredAtUtc);
