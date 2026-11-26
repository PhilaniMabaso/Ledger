using Dapper;
using Ledger.Api.Data;
using Ledger.Core.Abstractions;
using Ledger.Core.Domain;
using Microsoft.Data.SqlClient;

namespace Ledger.Tests.Integration;

internal sealed class LegacyCheckThenInsertRepository(string connectionString, TimeSpan checkToInsertLatency)
    : IAdjustmentRepository
{
    private readonly SqlAdjustmentRepository _inner = new(connectionString);

    public async Task<Adjustment?> TryInsertAsync(NewAdjustment adjustment, CancellationToken ct = default)
    {
        await using (var c = new SqlConnection(connectionString))
        {
            var exists = await c.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM dbo.Adjustments WHERE ExternalAdjustmentId = @Id",
                new { Id = adjustment.ExternalAdjustmentId });
            if (exists > 0) return null;
        }

        await Task.Delay(checkToInsertLatency, ct);

        return await _inner.TryInsertAsync(adjustment, ct);
    }

    public Task<Adjustment?> GetByExternalIdAsync(string id, CancellationToken ct = default) => _inner.GetByExternalIdAsync(id, ct);
    public Task<IReadOnlyList<Adjustment>> GetByCustomerAsync(string id, CancellationToken ct = default) => _inner.GetByCustomerAsync(id, ct);
    public Task<IReadOnlyList<Adjustment>> GetRecentByCustomerAsync(string id, int take, CancellationToken ct = default) =>
        _inner.GetRecentByCustomerAsync(id, take, ct);
}
