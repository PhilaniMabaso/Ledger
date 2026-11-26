using Ledger.Core.Abstractions;
using Ledger.Core.Domain;

namespace Ledger.Core;

public sealed class LedgerService(IAdjustmentRepository repository, IClock clock)
{
    public async Task<RecordOutcome> RecordAsync(NewAdjustment adjustment, CancellationToken ct = default)
    {
        //Here we insert the adjustment
        var inserted = await repository.TryInsertAsync(adjustment, ct);
        if (inserted is not null)
            return new RecordOutcome(RecordStatus.Created, inserted);
        
        // Here we look for the adjustment since it couldn't be inserted, because ExternalAdjustmentId is not unique
        var existing = await repository.GetByExternalIdAsync(adjustment.ExternalAdjustmentId, ct)
            ?? throw new InvalidOperationException(
                $"Adjustment '{adjustment.ExternalAdjustmentId}' was reported as a duplicate but could not be found.");

        return IsSameAdjustment(existing, adjustment)
            ? new RecordOutcome(RecordStatus.AlreadyRecorded, existing)
            : new RecordOutcome(RecordStatus.Conflict, existing);
    }

    public async Task<CustomerBalance> GetBalanceAsync(string customerId, CancellationToken ct = default)
    {
        var asOf = clock.UtcNow;
        var entries = await repository.GetByCustomerAsync(customerId, ct);
        return new CustomerBalance(customerId, BalanceCalculator.Calculate(entries, asOf), asOf);
    }

    public Task<IReadOnlyList<Adjustment>> GetRecentAsync(string customerId, int take, CancellationToken ct = default)
        => repository.GetRecentByCustomerAsync(customerId, take, ct);

    public Task<Adjustment?> GetByExternalIdAsync(string externalAdjustmentId, CancellationToken ct = default)
        => repository.GetByExternalIdAsync(externalAdjustmentId, ct);

    // This returns true for a retry and false for a conflict. 
    // A retry needs externalAdjustmentId ,customerId and amount to be the same
    private static bool IsSameAdjustment(Adjustment existing, NewAdjustment incoming) =>
        string.Equals(existing.CustomerId, incoming.CustomerId, StringComparison.OrdinalIgnoreCase)
        && existing.Amount == incoming.Amount;
}
