namespace Ledger.Core.Domain;

public sealed record Adjustment(
    long Id,
    string ExternalAdjustmentId,
    string CustomerId,
    decimal Amount,
    string Reason,
    string? Notes,
    DateTime OccurredAtUtc,
    DateTime RecordedAtUtc);
