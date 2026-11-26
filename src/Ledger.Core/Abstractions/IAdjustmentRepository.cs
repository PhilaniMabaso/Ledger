using Ledger.Core.Domain;

namespace Ledger.Core.Abstractions;

public interface IAdjustmentRepository
{
    Task<Adjustment?> TryInsertAsync(NewAdjustment adjustment, CancellationToken ct = default);

    Task<Adjustment?> GetByExternalIdAsync(string externalAdjustmentId, CancellationToken ct = default);

    Task<IReadOnlyList<Adjustment>> GetByCustomerAsync(string customerId, CancellationToken ct = default);

    Task<IReadOnlyList<Adjustment>> GetRecentByCustomerAsync(string customerId, int take, CancellationToken ct = default);
}
