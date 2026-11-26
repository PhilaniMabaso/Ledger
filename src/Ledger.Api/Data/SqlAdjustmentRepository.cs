using System.Data;
using Dapper;
using Ledger.Core.Abstractions;
using Ledger.Core.Domain;
using Microsoft.Data.SqlClient;

namespace Ledger.Api.Data;

public sealed class SqlAdjustmentRepository(string connectionString) : IAdjustmentRepository
{
    private const int UniqueConstraintViolation = 2627;
    private const int UniqueIndexViolation = 2601;

    private const string Columns =
        "Id, ExternalAdjustmentId, CustomerId, Amount, Reason, Notes, OccurredAtUtc, RecordedAtUtc";

    public async Task<Adjustment?> TryInsertAsync(NewAdjustment a, CancellationToken ct = default)
    {
        const string sql = """
            INSERT INTO dbo.Adjustments (ExternalAdjustmentId, CustomerId, Amount, Reason, Notes, OccurredAtUtc)
            OUTPUT inserted.Id, inserted.ExternalAdjustmentId, inserted.CustomerId, inserted.Amount,
                   inserted.Reason, inserted.Notes, inserted.OccurredAtUtc, inserted.RecordedAtUtc
            VALUES (@ExternalAdjustmentId, @CustomerId, @Amount, @Reason, @Notes, @OccurredAtUtc);
            """;

        var p = new DynamicParameters();
        p.Add("ExternalAdjustmentId", a.ExternalAdjustmentId, DbType.String, size: 100);
        p.Add("CustomerId", a.CustomerId, DbType.String, size: 50);
        p.Add("Amount", a.Amount, DbType.Decimal, precision: 19, scale: 2);
        p.Add("Reason", a.Reason, DbType.String, size: 200);
        p.Add("Notes", a.Notes, DbType.String, size: 1000);
        p.Add("OccurredAtUtc", a.OccurredAtUtc, DbType.DateTime2);

        await using var connection = new SqlConnection(connectionString);
        try
        {
            var row = await connection.QuerySingleAsync<AdjustmentRow>(
                new CommandDefinition(sql, p, cancellationToken: ct));
            return row.ToDomain();
        }
        // This is the catch that handle the non unique ExternalAdjustmentId then return a null
        catch (SqlException ex) when (ex.Number is UniqueConstraintViolation or UniqueIndexViolation)
        {
            return null;
        }
    }

    public async Task<Adjustment?> GetByExternalIdAsync(string externalAdjustmentId, CancellationToken ct = default)
    {
        const string sql = $"SELECT TOP (1) {Columns} FROM dbo.Adjustments WHERE ExternalAdjustmentId = @Id ORDER BY Id;";
        await using var connection = new SqlConnection(connectionString);
        var row = await connection.QuerySingleOrDefaultAsync<AdjustmentRow>(
            new CommandDefinition(sql, new { Id = new DbString { Value = externalAdjustmentId, Length = 100 } }, cancellationToken: ct));
        return row?.ToDomain();
    }

    public async Task<IReadOnlyList<Adjustment>> GetByCustomerAsync(string customerId, CancellationToken ct = default)
    {
        const string sql = $"SELECT {Columns} FROM dbo.Adjustments WHERE CustomerId = @CustomerId;";
        await using var connection = new SqlConnection(connectionString);
        var rows = await connection.QueryAsync<AdjustmentRow>(
            new CommandDefinition(sql, new { CustomerId = CustomerParam(customerId) }, cancellationToken: ct));
        return rows.Select(r => r.ToDomain()).ToList();
    }

    public async Task<IReadOnlyList<Adjustment>> GetRecentByCustomerAsync(string customerId, int take, CancellationToken ct = default)
    {
        const string sql = $"""
            SELECT TOP (@Take) {Columns}
            FROM dbo.Adjustments
            WHERE CustomerId = @CustomerId
            ORDER BY OccurredAtUtc DESC, Id DESC;
            """;
        await using var connection = new SqlConnection(connectionString);
        var rows = await connection.QueryAsync<AdjustmentRow>(
            new CommandDefinition(sql, new { CustomerId = CustomerParam(customerId), Take = take }, cancellationToken: ct));
        return rows.Select(r => r.ToDomain()).ToList();
    }

    private static DbString CustomerParam(string customerId) => new() { Value = customerId, Length = 50 };

    private sealed class AdjustmentRow
    {
        public long Id { get; set; }
        public string ExternalAdjustmentId { get; set; } = "";
        public string CustomerId { get; set; } = "";
        public decimal Amount { get; set; }
        public string Reason { get; set; } = "";
        public string? Notes { get; set; }
        public DateTime OccurredAtUtc { get; set; }
        public DateTime RecordedAtUtc { get; set; }

        public Adjustment ToDomain() => new(
            Id, ExternalAdjustmentId, CustomerId, Amount, Reason, Notes,
            DateTime.SpecifyKind(OccurredAtUtc, DateTimeKind.Utc),
            DateTime.SpecifyKind(RecordedAtUtc, DateTimeKind.Utc));
    }
}
